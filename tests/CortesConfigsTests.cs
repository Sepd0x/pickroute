using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using SRT;
using SRT.Core;

// Uma cópia de configs cortada a meio (a app morta entre dois ficheiros): a conta fica marcada no state.json ("Cut") até receber uma
// cópia inteira. Enquanto tem a marca nunca é a origem de uma cópia automática, e o que a pessoa mudou nela no jogo não se perde.
// Quase tudo passa pela janela a sério (fecho do CS2, login, conta nova, Sync now, Copy) ou pela loja, em pastas temporárias com um
// userdata inventado. O que é novo lê-se por reflexão e pelo JSON gravado, para o ficheiro compilar no código de antes.
static class CortesConfigsTests
{
    const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    // S: a última mudada no jogo; X: a que fica a meio; O e P: as outras
    const string S = "76561198000000201", X = "76561198000000202", O = "76561198000000203", P = "76561198000000204", N = "76561198000000205";
    static readonly CfgPart[] Partes = Enum.GetValues<CfgPart>();

    public static void Run(Action<string, bool, string> check)
    {
        var antes = Mundo.Vivos.Count;
        // a janela grava as definições na pasta dos testes: sai no fim o que não estava lá
        Paths.Ensure();
        var def = Paths.File(AppIds.Files.Settings);
        var havia = File.Exists(def);
        try
        {
            Automatico(check);
            Modos(check);
            SyncNow(check);
            CopyAMao(check);
            ContaNova(check);
            NaFila(check);
            PorETirar(check);
            Nuvem(check);
            Vistos(check);
            EscritasDaApp(check);
            Restauro(check);
            Formato(check);
            FicheiroCortado(check);
            LinhaNaPagina(check);
        }
        catch (Exception ex) { check("Cortes: os cenários correram até ao fim", false, ex.GetBaseException().ToString()); }
        finally
        {
            foreach (var m in Mundo.Vivos.Skip(antes).ToList()) m.Tira();
            if (!havia) foreach (var f in new[] { def, def + ".prev" }) try { File.Delete(f); } catch { }
        }
    }

    // ---------------- o mundo de teste

    static string Bloco(string nome, params string[] kv) => Cs2Config.Crlf("\"config\"\n{\n\t\"" + nome + "\"\n\t{\n" + string.Concat(kv.Chunk(2).Select(x => $"\t\t\"{x[0]}\"\t\t\"{x[1]}\"\n")) + "\t}\n}\n");

    /// <summary>Os textos de uma conta "número n": cada valor diz de quem veio.</summary>
    static string Texto(CfgPart p, int n, int? mira = null) => p switch
    {
        CfgPart.Keys => Bloco("bindings", "MOUSE4", "say " + n, "e", "+use"),
        CfgPart.Convars => Bloco("convars", "sensitivity", n.ToString(), "cl_crosshairsize", (mira ?? n).ToString(), "cl_crosshairstyle", "4"),
        CfgPart.Video => Cs2Config.Crlf($"\"video.cfg\"\n{{\n\t\"Version\"\t\t\"16\"\n\t\"setting.videocfg_shadow_quality\"\t\t\"{n}\"\n}}\n"),
        _ => Bloco("convars", "volume", n.ToString(), "mm_dedicated_search_maxping", "150"),
    };

    sealed class Mundo
    {
        internal static readonly List<Mundo> Vivos = new();
        public readonly string Raiz = Path.Combine(Path.GetTempPath(), "srt-cortes-" + Guid.NewGuid().ToString("N")[..8]);
        public string Ud => Path.Combine(Raiz, "userdata");
        public string Estado => Path.Combine(Raiz, "configs", "state.json");
        public readonly Settings Def = new() { PartConfigs = true, ConfigMode = CfgMode.Latest, ConfigOnLogin = true, ConfigOnNewAccount = true, ConfigCategories = Cs2Config.Categories.ToList() };
        public readonly List<string> Contas = new() { S, X, O, P };
        public bool Cs2Aberto;
        public Cs2ConfigStore Loja;
        public readonly List<string> Log = new();

        /// <summary>S (1) mudada há uma hora, as outras há dias.</summary>
        public Mundo(string modo = CfgMode.Latest)
        {
            Vivos.Add(this);
            Def.ConfigMode = modo;
            var n = 0;
            foreach (var id in Contas) { n++; foreach (var p in Partes) Poe(id, p, Texto(p, n), id == S ? DateTime.Now.AddHours(-1) : DateTime.Now.AddDays(-n)); }
            Abre();
            Loja.State.Known = Contas.ToList();
            Loja.SaveState();
        }

        /// <summary>Uma abertura nova da app: a loja lida do disco.</summary>
        public Cs2ConfigStore Abre()
        {
            Loja = new Cs2ConfigStore(Ud, Path.GetDirectoryName(Estado)) { Cs2Running = () => Cs2Aberto, Cs2StartedAt = () => null, MainId = () => Def.ConfigMode == CfgMode.Main ? Def.ConfigMainId : null,
                ProOf = id => Def.ConfigOwnLook.GetValueOrDefault(id) };
            typeof(Cs2ConfigStore).GetProperty("Mode")?.SetValue(Loja, (Func<string>)(() => Def.ConfigMode));
            typeof(Cs2ConfigStore).GetProperty("Ticked")?.SetValue(Loja, (Func<IEnumerable<string>>)(() => Def.ConfigCategories));
            return Loja;
        }

        string Caminho(string id, CfgPart p) => Path.Combine(Ud, Cs2Config.Id32(id), "730", Cs2Config.PathsOf(p).Local);

        public void Poe(string id, CfgPart p, string texto, DateTime? quando = null)
        {
            var f = Caminho(id, p);
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, texto);
            File.SetLastWriteTime(f, quando ?? DateTime.Now.AddSeconds(-5));
        }

        public string Le(string id, CfgPart p) => File.Exists(Caminho(id, p)) ? File.ReadAllText(Caminho(id, p)) : null;

        /// <summary>De quem é cada valor da conta: "K1 S1 X1 V1 M1" (teclas, sensibilidade, mira, vídeo, volume).</summary>
        public string De(string id)
        {
            string V(CfgPart p, string k) => Cs2Config.Flatten(Le(id, p), p)?.GetValueOrDefault(k)?.Replace("say ", "").Replace(".000000", "") ?? "-";
            return $"K{V(CfgPart.Keys, "MOUSE4")} S{V(CfgPart.Convars, "sensitivity")} X{V(CfgPart.Convars, "cl_crosshairsize")} V{V(CfgPart.Video, "setting.videocfg_shadow_quality")} M{V(CfgPart.Machine, "volume")}";
        }

        public string Todas(params string[] ids) => string.Join(" | ", (ids.Length > 0 ? ids : Contas.ToArray()).Select(De));

        public CfgJob Job(string de, string para, string razao = CfgTrigger.Closed, params string[] cats) =>
            new() { SourceId = de, Target = para, Reason = razao, At = DateTime.Now, Categories = cats.Length > 0 ? cats.ToList() : Def.ConfigCategories.ToList() };

        /// <summary>
        /// A app morta a meio de uma cópia: o ficheiro <paramref name="parte"/> do destino não se deixa trocar, por isso só entram os de
        /// antes dele. Depois o state.json volta ao que era antes da cópia, menos a marca: o que o disco tinha no instante da morte.
        /// </summary>
        public void Corta(CfgJob j, CfgPart parte) => Corta(j, Caminho(j.Target, parte));

        public void Corta(CfgJob j, string preso)
        {
            var velho = JsonNode.Parse(File.ReadAllText(Estado))!.AsObject();
            using (new FileStream(preso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                try { Loja.Push(j, "corte"); } catch (IOException) { }
            var marca = JsonNode.Parse(File.ReadAllText(Estado))!.AsObject()["Cut"];
            velho.Remove("Cut");
            if (marca != null) velho["Cut"] = marca.DeepClone();
            File.WriteAllText(Estado, velho.ToJsonString());
            File.Delete(Estado + ".prev");
            Abre();
        }

        /// <summary>
        /// A app morta antes ou depois de escrever um ficheiro: a ação corre inteira, e o disco volta ao que tinha nesse instante (o state.json
        /// de antes, com a marca se ela lá esteve durante a escrita, e o ficheiro velho se a morte foi antes dele).
        /// </summary>
        public void Morre(Action<Mundo> faz, string id, CfgPart parte, bool depois)
        {
            var velho = JsonNode.Parse(File.ReadAllText(Estado))!.AsObject();
            var texto = Le(id, parte);
            var quando = File.GetLastWriteTime(Caminho(id, parte));
            JsonNode marca = null;
            var fim = false;
            var t = new Thread(() =>
            {
                while (!Volatile.Read(ref fim))
                    try
                    {
                        using var s = new FileStream(Estado, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        var j = new StreamReader(s).ReadToEnd();
                        if (j.Contains("\"Cut\"") && JsonNode.Parse(j)!["Cut"] is { } c) marca = c.DeepClone();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
            });
            t.Start();
            faz(this);
            Volatile.Write(ref fim, true);
            t.Join();
            if (marca != null) velho["Cut"] = marca;
            File.WriteAllText(Estado, velho.ToJsonString());
            File.Delete(Estado + ".prev");
            if (!depois) Poe(id, parte, texto, quando);
            Abre();
        }

        public JsonObject Marca(string id) => JsonNode.Parse(File.ReadAllText(Estado))!.AsObject()["Cut"]?.AsObject()[id] as JsonObject;

        public void PoeMarca(string id, JsonNode marca)
        {
            var j = JsonNode.Parse(File.ReadAllText(Estado))!.AsObject();
            j["Cut"] = new JsonObject { [id] = marca?.DeepClone() };
            File.WriteAllText(Estado, j.ToJsonString());
            Abre();
        }

        /// <summary>A pessoa jogou com a conta e mudou a mira.</summary>
        public void Joga(string id, int mira = 77)
        {
            var c = Vcfg.Parse(Le(id, CfgPart.Convars));
            c.Child("config").Child("convars").Set("cl_crosshairsize", mira.ToString());
            Poe(id, CfgPart.Convars, Cs2Config.Crlf(Vcfg.Write(c)), DateTime.Now);
        }

        /// <summary>A linha por baixo da linha da Sync, como a página a mostra agora ("" escondida).</summary>
        public string Linha()
        {
            string linha = null;
            Exception erro = null;
            var t = new Thread(() =>
            {
                try
                {
                    var w = Janela(null, Contas);
                    var texto = new System.Windows.Controls.TextBlock();
                    typeof(MainWindow).GetField("CfgWaitText", Inst)!.SetValue(w, texto);
                    typeof(MainWindow).GetMethod("ShowCfgWait", Inst)!.Invoke(w, null);
                    linha = texto.Visibility == System.Windows.Visibility.Visible ? texto.Text : "";
                }
                catch (Exception ex) { erro = ex.GetBaseException(); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            return erro?.ToString() ?? linha;
        }

        /// <summary>O CS2 fecha com a página Configs aberta (visível numa janela fora do ecrã) ou fechada: a linha que lá fica ("" escondida).</summary>
        public string LinhaAoFechar(bool aberta)
        {
            string linha = null;
            Exception erro = null;
            var t = new Thread(() =>
            {
                try
                {
                    var w = Janela(null, Contas);
                    var texto = new System.Windows.Controls.TextBlock { Visibility = System.Windows.Visibility.Collapsed };
                    typeof(MainWindow).GetField("CfgWaitText", Inst)!.SetValue(w, texto);
                    var pagina = new System.Windows.Controls.Grid();
                    typeof(MainWindow).GetField("PageConfigs", Inst)!.SetValue(w, pagina);
                    using var fora = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("teste") { WindowStyle = 0, Width = 10, Height = 10, PositionX = -5000, PositionY = -5000 });
                    if (aberta) fora.RootVisual = pagina;
                    if (pagina.IsVisible != aberta) throw new InvalidOperationException("a página de teste não ficou como devia");
                    typeof(MainWindow).GetMethod("ConfigsCs2Closed", Inst)!.Invoke(w, null);
                    linha = texto.Visibility == System.Windows.Visibility.Visible ? texto.Text : "";
                }
                catch (Exception ex) { erro = ex.GetBaseException(); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            return erro?.ToString() ?? linha;
        }

        /// <summary>
        /// A página Configs cheia como numa visita (as leituras do disco e o enchimento a sério, nos controlos dela sem o XAML), e depois um
        /// clique em What to copy que deixa tudo sem visto: a linha ("" escondida) em cada momento, e o que falhou.
        /// </summary>
        public (string Visita, string Clique, string Falhou) LinhaNaVisita()
        {
            string visita = null, clique = null, falhou = null;
            void Ouve(LogEntry e) { if (e.Text.Contains("Configs page")) falhou = e.Text; }
            SRT.Core.Log.Added += Ouve;
            var t = new Thread(() =>
            {
                try
                {
                    var w = Janela(null, Contas);
                    foreach (var f in typeof(MainWindow).GetFields(Inst).Where(f => f.Name.StartsWith("Cfg") || f.Name.StartsWith("_cfg")))
                        if (f.GetValue(w) == null && !f.FieldType.IsAbstract && f.FieldType.GetConstructor(Type.EmptyTypes) != null) f.SetValue(w, Activator.CreateInstance(f.FieldType));
                    object Campo(string n) => typeof(MainWindow).GetField(n, Inst)!.GetValue(w);
                    var linha = (System.Windows.Controls.TextBlock)Campo("CfgWaitText");
                    linha.Visibility = System.Windows.Visibility.Collapsed;
                    string Ve() => linha.Visibility == System.Windows.Visibility.Visible ? linha.Text : "";
                    var cats = (System.Windows.Controls.Panel)Campo("CfgCats");
                    cats.Children.Clear();
                    foreach (var c in Cs2Config.Categories) cats.Children.Add(new System.Windows.Controls.CheckBox { Tag = c });
                    var disco = MainWindow.ReadCfgDisk(Loja, Contas, new Dictionary<string, IReadOnlyDictionary<string, string>>());
                    typeof(MainWindow).GetMethod("ShowConfigs", Inst, new[] { typeof(MainWindow.CfgDiskView) })!.Invoke(w, new object[] { disco });
                    visita = Ve();
                    foreach (System.Windows.Controls.CheckBox c in cats.Children) c.IsChecked = false;
                    typeof(MainWindow).GetMethod("CfgCategory_Click", Inst)!.Invoke(w, new object[] { null, null });
                    clique = Ve();
                }
                catch (Exception ex) { falhou = ex.GetBaseException().ToString(); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            SRT.Core.Log.Added -= Ouve;
            Def.ConfigCategories = Cs2Config.Categories.ToList();
            return (visita, clique, falhou);
        }

        /// <summary>As linhas da lista de contas da página Configs. Troca-se inteira: a que uma página encheu só se muda na thread dela.</summary>
        public System.Collections.ObjectModel.ObservableCollection<CfgAccountRow> Linhas = new();

        MainWindow Janela(string ativa, IEnumerable<string> conhecidas)
        {
            var w = (MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
            void Set(string f, object v) => typeof(MainWindow).GetField(f, Inst)!.SetValue(w, v);
            Set("_s", Def);
            Set("_cfg", Loja);
            Set("_cs2", new Cs2Launch());
            Set("_steamIds", conhecidas.ToList());
            Set("_cfgRows", Linhas);
            // a página está fechada (IsVisible falso), sem a construir
            Set("PageConfigs", System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(System.Windows.Controls.Grid)));
            var i = 0;
            Set("_accounts", Contas.Select(id => new AccountItem(new LocalAccount(id, "login" + id[^1], Nome(id), false, 0), new AccountMeta { LastUsed = DateTime.Now.AddDays(-1 - i++) }) { Active = id == ativa }).ToList());
            return w;
        }

        public static string Nome(string id) => "conta" + "0SXOPN"[id[^1] - '0'];

        /// <summary>Um dos gatilhos da janela, com o Log dele. Sem janela no ecrã o fim (o toast, a página) pode rebentar, depois de escrever.</summary>
        public string Chama(string metodo, string ativa = null, params object[] args)
        {
            Log.Clear();
            SRT.Core.Log.Info("teste: " + metodo);   // uma linha igual à anterior contava como repetida e não chegava
            void Ouve(LogEntry e) { lock (Log) Log.Add(e.Text); }
            SRT.Core.Log.Added += Ouve;
            try
            {
                var w = Janela(ativa, Contas);
                if (metodo == "ConfigsBeforeLogin") args = new object[] { new AccountItem(new LocalAccount((string)args[0], "l", "l", false, 0), new AccountMeta()) };
                typeof(MainWindow).GetMethods(Inst).Single(m => m.Name == metodo && m.GetParameters().Length == args.Length).Invoke(w, args);
            }
            catch (TargetInvocationException) { }
            finally { SRT.Core.Log.Added -= Ouve; }
            return string.Join(" / ", Log);
        }

        public string Fecha() => Chama("ConfigsCs2Closed");
        public string Sync(string ativa = null) => Chama("CfgSyncNow_Click", ativa, null, null);
        public string Entra(string id, string antes) => Chama("ConfigsBeforeLogin", antes, id);
        public string Copy(string de, params string[] para) =>
            Chama("RunCfgJobs", null, para.Select(t => Job(de, t, CfgTrigger.Copy)).ToList(), CfgTrigger.Copy, true, null);

        public void Tira() { Vivos.Remove(this); try { Directory.Delete(Raiz, true); } catch { } }
    }

    const string De1 = "K1 S1 X1 V1 M1", De2 = "K2 S2 X2 V2 M2", De3 = "K3 S3 X3 V3 M3", De4 = "K4 S4 X4 V4 M4";

    // ---------------- Latest change wins, sem ninguém carregar em nada

    static void Automatico(Action<string, bool, string> check)
    {
        // O CS2 só volta a fechar depois de a pessoa jogar na conta a meio e mudar a mira
        foreach (var corte in new[] { CfgPart.Video, CfgPart.Machine, CfgPart.Convars })
        {
            var m = new Mundo();
            m.Corta(m.Job(S, X), corte);
            var meio = m.De(X);
            m.Joga(X);
            var log = m.Fecha();
            check($"Cortes: cortada no {corte}, a conta a meio que mudou no jogo não passa às outras e a mudança fica",
                meio != De1 && meio != De2 && m.Todas(S, O, P) == $"{De1} | {De3} | {De4}" && m.De(X) == meio.Replace("X2", "X77"), $"{meio} -> {m.Todas()}");
            check($"Cortes: cortada no {corte}, o Log diz qual é a conta e que é um Copy que resolve", log.Contains("contaX") && log.Contains("cut short") && log.Contains("Use Copy") && !log.Contains("Sync now"), log);
        }

        // Sem ninguém jogar, a volta seguinte acaba-a e a origem é a certa
        var s = new Mundo();
        s.Corta(s.Job(S, X), CfgPart.Machine);
        s.Fecha();
        check("Cortes: sem ninguém jogar, o fecho seguinte do CS2 deixa todas certas e a marca sai", s.Todas() == $"{De1} | {De1} | {De1} | {De1}" && s.Marca(X) == null, s.Todas());
        s.Abre();
        check("Cortes: depois disso a conta que esteve a meio não passa por última mudada", s.Loja.PickLatest(s.Contas) == S, s.Loja.PickLatest(s.Contas) ?? "null");

        // O CS2 regrava os ficheiros sem a pessoa mudar nada: outra ordem, outro formato dos números, a cache dele
        var r = new Mundo();
        r.Corta(r.Job(S, X), CfgPart.Convars);
        r.Poe(X, CfgPart.Convars, Bloco("convars", "cl_crosshairstyle", "4.000000", "cl_crosshairsize", "2.000000", "sensitivity", "2.0"), DateTime.Now);
        r.Poe(X, CfgPart.Machine, Bloco("convars", "mm_dedicated_search_maxping", "150", "cachedvalue_x", "9", "volume", "1.000000"), DateTime.Now);
        r.Fecha();
        check("Cortes: o CS2 a regravar os ficheiros sem mudar nada não conta como mudança da pessoa", r.Todas() == $"{De1} | {De1} | {De1} | {De1}", r.Todas());

        // Um ficheiro que não se lê conta como mudado
        var l = new Mundo();
        l.Corta(l.Job(S, X), CfgPart.Convars);
        using (new FileStream(Path.Combine(l.Ud, Cs2Config.Id32(X), "730", Cs2Config.PathsOf(CfgPart.Convars).Local), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            l.Fecha();
        check("Cortes: um ficheiro da conta a meio que não se lê conta como mudado (nada se copia)", l.Todas(S, O, P) == $"{De1} | {De3} | {De4}", l.Todas());

        // A conta com a marca apagada do userdata não prende as outras, e a marca fica para quando voltar
        var a = new Mundo();
        a.Corta(a.Job(S, X), CfgPart.Machine);
        a.Joga(X);
        Directory.Move(Path.Combine(a.Ud, Cs2Config.Id32(X)), Path.Combine(a.Raiz, "apagada"));
        a.Contas.Remove(X);
        a.Fecha();
        a.Contas.Add(X);
        a.Fecha();
        check("Cortes: sem a pasta da conta no userdata, a marca não prende as outras e fica gravada", a.Todas(S, O, P) == $"{De1} | {De1} | {De1}" && (a.Marca(X) != null || a.De(X) == De1), a.Todas());

        // A pasta dela passou a ser uma junção: a app não a lê nem escreve, por isso também não prende as outras
        a = new Mundo();
        a.Corta(a.Job(S, X), CfgPart.Machine);
        a.Joga(X);
        var pasta = Path.Combine(a.Ud, Cs2Config.Id32(X), "730");
        Directory.Move(pasta, Path.Combine(a.Raiz, "fora"));
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", $"/c mklink /J \"{pasta}\" \"{Path.Combine(a.Raiz, "fora")}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true }))
            p.WaitForExit(10000);
        if (Directory.Exists(pasta))
        {
            a.Fecha();
            check("Cortes: com a pasta da conta numa junção, a marca não prende as outras", a.Todas(S, O, P) == $"{De1} | {De1} | {De1}" && a.De(X).Contains("X77"), a.Todas());
            Directory.Delete(pasta);   // só a junção
        }
        else Console.WriteLine("SALTO Cortes: a pasta numa junção (mklink /J não correu)");

        // Com o Sync desligado nela, a conta não é origem nem destino: não prende as outras
        var d = new Mundo();
        d.Corta(d.Job(S, X), CfgPart.Machine);
        d.Joga(X);
        d.Def.ConfigOptOut.Add(X);
        var antes = d.De(X);
        d.Fecha();
        check("Cortes: com o Sync desligado nela, a conta a meio não prende as outras", d.Todas(S, O, P) == $"{De1} | {De1} | {De1}" && d.De(X) == antes, d.Todas());
    }

    // ---------------- os três modos: a conta a meio como origem e como destino

    static void Modos(Action<string, bool, string> check)
    {
        // main: a principal a meio (um Copy para ela, cortado) não passa a ninguém
        var m = new Mundo(CfgMode.Main);
        m.Def.ConfigMainId = X;
        m.Corta(m.Job(S, X, CfgTrigger.Copy), CfgPart.Machine);
        var log = m.Entra(O, S);
        check("Cortes: em main, a principal a meio não passa a nenhuma conta, e o Log diz porquê", m.De(O) == De3 && log.Contains("contaX") && log.Contains("main account") && log.Contains("Use Copy"), $"{m.De(O)} {log}");
        log = m.Sync();
        check("Cortes: em main, o Sync now também não copia da principal a meio", m.Todas(S, O, P) == $"{De1} | {De3} | {De4}" && log.Contains("contaX"), $"{m.Todas()} {log}");

        // previous: a conta em uso ficou a meio
        m = new Mundo(CfgMode.Previous);
        m.Corta(m.Job(S, X, CfgTrigger.Login), CfgPart.Machine);
        m.Joga(X);
        log = m.Entra(O, X);
        check("Cortes: em previous, a conta anterior a meio não passa à seguinte, e o Log diz porquê", m.De(O) == De3 && log.Contains("contaX") && log.Contains("used before") && log.Contains("Use Copy"), $"{m.De(O)} {log}");
        m.Entra(O, S);
        check("Cortes: em previous, de outra conta inteira continua a copiar", m.De(O) == De1, m.De(O));

        // Como destino, só o Latest change wins a salta
        m = new Mundo(CfgMode.Main);
        m.Def.ConfigMainId = S;
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Joga(X);
        m.Entra(X, O);
        check("Cortes: em main, a conta a meio que mudou no jogo recebe a principal como as outras, com cópia de segurança, e a marca sai",
            m.De(X) == De1 && m.Marca(X) == null && m.Loja.Backups().Any(b => b.SteamId == X && File.ReadAllText(Path.Combine(b.Dir, Cs2Config.PathsOf(CfgPart.Convars).Local)).Contains("77")), m.De(X));

        m = new Mundo(CfgMode.Main);
        m.Def.ConfigMainId = S;
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Joga(X);
        m.Sync();
        check("Cortes: em main, o Sync now também", m.Todas() == $"{De1} | {De1} | {De1} | {De1}" && m.Marca(X) == null, m.Todas());

        m = new Mundo(CfgMode.Previous);
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Joga(X);
        m.Entra(X, S);
        check("Cortes: em previous, a conta a meio que mudou no jogo recebe a anterior como as outras, e a marca sai", m.De(X) == De1 && m.Marca(X) == null, m.De(X));

        // Latest: o login também espera
        m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Joga(X);
        var antes = m.De(X);
        log = m.Entra(X, S) + m.Entra(O, S);
        check("Cortes: em Latest change wins, o login não copia para ninguém enquanto espera", m.Todas(X, O) == $"{antes} | {De3}" && log.Contains("contaX"), $"{m.Todas()} {log}");
    }

    // ---------------- Sync now, em Latest change wins

    static void SyncNow(Action<string, bool, string> check)
    {
        var m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Sync();
        check("Cortes: o Sync now escreve na conta a meio que não mudou no jogo e tira a marca", m.Todas() == $"{De1} | {De1} | {De1} | {De1}" && m.Marca(X) == null, m.Todas());

        m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Joga(X);
        var antes = m.De(X);
        var log = m.Sync();
        check("Cortes: o Sync now salta a conta a meio que mudou no jogo e copia às outras", m.De(X) == antes && m.Todas(S, O, P) == $"{De1} | {De1} | {De1}" && m.Marca(X) != null, m.Todas());
        check("Cortes: e o Log diz qual saltou e porquê", log.Contains("contaX not changed") && log.Contains("changed in CS2 after a copy to it was cut short") && log.Contains("Use Copy"), log);

        // Só a conta a meio mudou no jogo: não há de onde copiar, e não se copia dela
        m = new Mundo();
        foreach (var id in new[] { S, O, P }) m.Loja.State.Written[id] = Partes.ToDictionary(p => p.ToString(), p => Cs2Config.Sha(m.Le(id, p)));
        m.Loja.SaveState();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Joga(X);
        log = m.Sync();
        check("Cortes: o Sync now sem outra conta mudada não copia da que ficou a meio, e o Log diz porquê", m.Todas(S, O, P) == $"{De1} | {De3} | {De4}" && log.Contains("contaX"), $"{m.Todas()} {log}");
    }

    // ---------------- Copy, escolhido pela pessoa

    static void CopyAMao(Action<string, bool, string> check)
    {
        // Dela, mudada no jogo: é a config que a pessoa quer; a marca sai e a sincronização volta com ela
        var m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Joga(X);
        var dela = m.De(X);
        var log = m.Copy(X, O);
        check("Cortes: um Copy a partir da conta a meio corre e tira a marca, e o Log diz que ela ficou a meio", m.De(O) == dela && m.Marca(X) == null && log.Contains("contaX") && log.Contains("cut short"), $"{m.De(O)} {log}");
        m.Abre();
        m.Fecha();
        check("Cortes: depois do Copy a partir dela, a mudança da pessoa passa às outras", m.Todas() == string.Join(" | ", Enumerable.Repeat(dela, 4)), m.Todas());

        // Dela, sem mudança no jogo: não passa a ser a "última mudada" por causa da metade que a app escreveu
        m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Copy(X, O);
        m.Abre();
        check("Cortes: depois de um Copy a partir da conta a meio que não mudou, a última mudada continua a ser a outra", m.Marca(X) == null && m.Loja.PickLatest(new[] { S, X, P }) == S, m.Loja.PickLatest(new[] { S, X, P }));

        // Para ela
        m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Joga(X);
        m.Copy(S, X);
        check("Cortes: um Copy para a conta a meio escreve por cima (com cópia de segurança) e tira a marca", m.De(X) == De1 && m.Marca(X) == null
            && m.Loja.Backups().Any(b => b.SteamId == X && b.Files.Any(f => File.ReadAllText(Path.Combine(b.Dir, f)).Contains("\"77\""))), m.De(X));
        m.Abre();
        m.Fecha();
        check("Cortes: depois do Copy para ela, a sincronização volta", m.Todas() == $"{De1} | {De1} | {De1} | {De1}", m.Todas());

        // Um ficheiro da conta a meio passou a só de leitura: fica como está, e o Copy tira a marca na mesma (com e sem mais para escrever)
        foreach (var tudo in new[] { false, true })
        {
            m = new Mundo();
            m.Corta(m.Job(S, X), CfgPart.Machine);
            if (tudo) foreach (var p in Partes.Where(p => p != CfgPart.Machine)) m.Poe(X, p, Texto(p, 1));
            var preso = Path.Combine(m.Ud, Cs2Config.Id32(X), "730", Cs2Config.PathsOf(CfgPart.Machine).Local);
            File.SetAttributes(preso, FileAttributes.ReadOnly);
            m.Loja.Push(m.Job(S, X), "a");
            var auto = m.Marca(X) != null;
            m.Copy(S, X);
            check($"Cortes: um Copy tira a marca mesmo com um ficheiro só de leitura, que fica como está ({(tudo ? "só falta esse" : "faltam outros")}); a sincronização não", auto && m.Marca(X) == null && m.De(X) == "K1 S1 X1 V1 M2", $"{auto} {m.De(X)}");
            File.SetAttributes(preso, FileAttributes.Normal);
        }
    }

    // ---------------- contas novas

    static void ContaNova(Action<string, bool, string> check)
    {
        Mundo ComNova(string modo)
        {
            var m = new Mundo(modo);
            m.Corta(m.Job(S, X), CfgPart.Machine);
            m.Contas.Add(N);
            Directory.CreateDirectory(Path.Combine(m.Ud, Cs2Config.Id32(N), "730"));
            return m;
        }
        var m = ComNova(CfgMode.Latest);
        m.Chama("ConfigsAccountsLoaded");
        check("Cortes: uma conta nova recebe da última mudada, e não da que ficou a meio", m.De(N).Replace("V-", "V1") == De1, m.De(N));

        m = ComNova(CfgMode.Latest);
        m.Joga(X);
        var log = m.Chama("ConfigsAccountsLoaded");
        check("Cortes: uma conta nova não recebe nada enquanto a sincronização espera, e o Log diz porquê", m.De(N) == "K- S- X- V- M-" && log.Contains("contaX") && log.Contains("Use Copy"), $"{m.De(N)} {log}");

        // Uma conta nova com um pro leva o resto de outra conta: nunca da que está a meio
        foreach (var modo in new[] { CfgMode.Off, CfgMode.Latest })
        {
            m = ComNova(modo);
            m.Def.ConfigProOnNew = true;
            m.Def.ConfigOnNewAccount = false;
            m.Def.ConfigMainId = X;
            log = m.Chama("ConfigsAccountsLoaded", X);
            check($"Cortes: uma conta nova com um pro leva o resto de outra conta que não a que está a meio ({modo})", m.De(N).StartsWith("K1 S1"), $"{m.De(N)} {log}");
        }
        m = ComNova(CfgMode.Latest);
        m.Def.ConfigProOnNew = true;
        m.Def.ConfigOnNewAccount = false;
        m.Joga(X);
        m.Chama("ConfigsAccountsLoaded", X);
        check("Cortes: e não leva o resto enquanto a sincronização espera", m.De(N).StartsWith("K- S-"), m.De(N));
    }

    // ---------------- a fila (cópias pedidas com o CS2 aberto)

    static void NaFila(Action<string, bool, string> check)
    {
        // Uma cópia automática na fila, com a conta a meio mudada no jogo: fica à espera; o que a pessoa pediu entra
        var m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Cs2Aberto = true;
        m.Loja.Push(m.Job(S, O, CfgTrigger.New), "f1");
        m.Loja.Push(m.Job(S, P, CfgTrigger.Copy), "f2");
        m.Cs2Aberto = false;
        m.Joga(X);
        m.Fecha();
        check("Cortes: na fila, a cópia automática espera e o Copy pedido entra", m.Todas(O, P) == $"{De3} | {De1}" && m.Loja.State.Pending.Count == 1, m.Todas() + " " + m.Loja.State.Pending.Count);
        m.Copy(S, X);
        m.Fecha();
        check("Cortes: depois do Copy que resolve, a cópia que esperava na fila entra", m.De(O) == De1 && m.Loja.State.Pending.Count == 0, m.De(O));

        // Um Sync now pedido com o CS2 aberto, e a pessoa muda a conta a meio antes de ele fechar
        m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Cs2Aberto = true;
        m.Loja.Push(m.Job(S, X, CfgTrigger.Manual), "f1");
        m.Loja.Push(m.Job(S, O, CfgTrigger.Manual), "f1");
        m.Joga(X);
        var antes = m.De(X);
        m.Cs2Aberto = false;
        var r = m.Loja.FlushPending("f2");
        check("Cortes: um Sync now na fila também salta a conta a meio que mudou no jogo", m.De(X) == antes && m.De(O) == De1 && r.Any(x => x.Target == X && x.Outcome == CfgOutcome.Skipped), $"{m.Todas()} {string.Join(",", r.Select(x => x.Outcome))}");

        // Uma cópia da fila cuja origem ficou a meio: a automática não se faz, o Copy da pessoa sim
        m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        var meio = m.De(X);
        m.Cs2Aberto = true;
        m.Loja.Push(m.Job(X, O, CfgTrigger.Login), "f1");
        m.Loja.Push(m.Job(X, P, CfgTrigger.Copy), "f1");
        m.Cs2Aberto = false;
        m.Loja.FlushPending("f2");
        check("Cortes: na fila, a automática que copiava da conta a meio não se faz; o Copy sim", m.Todas(O, P) == $"{De3} | {meio}", m.Todas());

        // Cortada a cópia que saiu da fila: a marca está lá na abertura seguinte
        m = new Mundo();
        m.Cs2Aberto = true;
        m.Loja.Push(m.Job(S, X, CfgTrigger.Copy), "f1");
        m.Cs2Aberto = false;
        using (new FileStream(Path.Combine(m.Ud, Cs2Config.Id32(X), "730", Cs2Config.PathsOf(CfgPart.Machine).Local), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            m.Loja.FlushPending("f2");
        check("Cortes: uma cópia da fila cortada a meio deixa a conta marcada", m.De(X) != De1 && m.De(X) != De2 && m.Marca(X) != null, m.De(X));
    }

    // ---------------- pôr e tirar a marca

    static string Sha(CfgPart p, int n, int? mira = null) => Cs2Config.SettingsSha(p, Texto(p, n, mira));

    static string Partido(JsonObject marca, string onde) => marca?[onde] is JsonObject o ? string.Join(" ", o.Select(x => x.Key + ":" + Quem(x.Key, x.Value!.ToString()))) : "-";

    /// <summary>De que conta de exemplo é o SHA (1 a 9), ou "?".</summary>
    static string Quem(string parte, string sha) => Enumerable.Range(1, 9).Where(n => Sha(Enum.Parse<CfgPart>(parte), n) == sha).Select(n => n.ToString()).FirstOrDefault() ?? "?";

    static void PorETirar(Action<string, bool, string> check)
    {
        // O state.json que não se grava: nada se escreve na conta
        var m = new Mundo();
        File.SetAttributes(m.Estado, FileAttributes.ReadOnly);
        CfgResult r = null;
        try { r = m.Loja.Push(m.Job(S, X), "r1"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        File.SetAttributes(m.Estado, FileAttributes.Normal);
        check("Cortes: se a marca não se grava, nada se escreve nessa conta", m.De(X) == De2 && r?.Outcome == CfgOutcome.Failed && m.Marca(X) == null, $"{m.De(X)} {r?.Outcome} {r?.Detail}");
        r = m.Loja.Push(m.Job(S, X), "r2");
        check("Cortes: e a cópia seguinte entra, sem marca no fim", m.De(X) == De1 && r.Outcome == CfgOutcome.Copied && m.Marca(X) == null, m.De(X));

        // O que a marca diz: tudo o que lá estava, e só as partes deste plano
        m = new Mundo();
        m.Corta(m.Job(S, X, CfgTrigger.Closed, "binds", "crosshair", "game"), CfgPart.Convars);
        var a = m.Marca(X);
        check("Cortes: a marca tem o que lá estava antes (as quatro partes) e o que ia ser escrito (só as da cópia)",
            Partido(a, "Before") == "Keys:2 Convars:2 Video:2 Machine:2" && Partido(a, "Writes") == "Keys:1 Convars:1" && DateTime.TryParse(a!["At"]!.ToString(), out _), a?.ToJsonString() ?? "sem marca");

        // Uma escrita que falha a meio com a app viva também a deixa; uma que falha antes do primeiro ficheiro não
        m = new Mundo();
        using (new FileStream(Path.Combine(m.Ud, Cs2Config.Id32(X), "730", Cs2Config.PathsOf(CfgPart.Machine).Local), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            try { m.Loja.Push(m.Job(S, X), "f"); } catch (IOException) { }
        check("Cortes: uma escrita que falha a meio deixa a marca", m.Marca(X) != null && m.De(X) != De2, m.De(X));
        m.Joga(X);
        m.Fecha();
        check("Cortes: e essa conta, mudada no jogo, não passa às outras", m.Todas(S, O, P) == $"{De1} | {De3} | {De4}", m.Todas());
        m = new Mundo();
        using (new FileStream(Path.Combine(m.Ud, Cs2Config.Id32(X), "730", Cs2Config.PathsOf(CfgPart.Keys).Local), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            try { m.Loja.Push(m.Job(S, X), "f"); } catch (IOException) { }
        check("Cortes: uma que falha antes do primeiro ficheiro não deixa marca (a conta está como estava)", m.Marca(X) == null && m.De(X) == De2, m.De(X));

        // Segunda morte, de outra origem: o "antes" fica o da pessoa, e o que a app já tinha escrito é da app
        m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);   // teclas e vídeo de S
        m.Corta(m.Job(O, X), CfgPart.Machine);   // teclas e vídeo de O
        a = m.Marca(X);
        check("Cortes: segunda morte, o antes fica o primeiro, menos no que a app já tinha escrito", Partido(a, "Before") == "Keys:1 Convars:2 Video:1 Machine:2" && Partido(a, "Writes") == "Keys:3 Convars:3 Video:3 Machine:3", a?.ToJsonString() ?? "sem marca");
        m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.PoeMarca(X, a);                        // a segunda morre antes de escrever: a marca é a nova, os ficheiros são os da primeira
        m.Fecha();
        check("Cortes: segunda morte antes de escrever, a metade da primeira não passa por mudança da pessoa", m.Todas() == $"{De1} | {De1} | {De1} | {De1}", m.Todas());
        m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Joga(X);
        m.Corta(m.Job(O, X, CfgTrigger.Copy), CfgPart.Video);   // um Copy à mão, cortado antes de chegar à mira
        m.Fecha();
        check("Cortes: segunda morte, o que a pessoa tinha mudado no jogo continua a contar como mudado", m.De(X).Contains("X77") && m.Todas(S, O, P) == $"{De1} | {De3} | {De4}", m.Todas());

        // Já igual em todas as partes (a morte foi depois do último ficheiro): a cópia seguinte tira a marca
        m = new Mundo();
        m.Loja.Push(m.Job(S, X), "c");
        m.PoeMarca(X, new JsonObject { ["At"] = "2026-12-22T10:00:00", ["Before"] = Shas(2), ["Writes"] = Shas(1) });
        r = m.Loja.Push(m.Job(S, X), "c2");
        check("Cortes: a cópia seguinte, com tudo já igual, tira a marca", r.Outcome == CfgOutcome.Same && m.Marca(X) == null, r.Outcome.ToString());

        // Uma parte que sai da marca com o que a cópia cortada escreveu é da app, por qualquer caminho: a conta não passa por última mudada
        // (o Restore e o Copy a partir dela estão nos casos deles)
        foreach (var (caminho, faz) in new (string, Action<Mundo>)[]
        {
            ("uma cópia inteira", x => x.Loja.Push(x.Job(S, X), "c")),
            ("uma cópia que encontra tudo já igual", x => { foreach (var p in Partes) x.Poe(X, p, Texto(p, 1), DateTime.Now); x.Loja.Push(x.Job(S, X), "c"); }),
            ("duas cópias de algumas partes", x => { x.Loja.Push(x.Job(S, X, CfgTrigger.Copy, "crosshair", "game", "video"), "c"); x.Loja.Push(x.Job(S, X, CfgTrigger.Copy, "binds", "hud"), "d"); }),
            ("um Sync now", x => x.Sync()),
            ("uma cópia de um snapshot", x => { x.Loja.SaveSnapshot("s", x.Loja.Read(S), "s"); x.Loja.Push(new CfgJob { Snapshot = "s", Target = X, Reason = CfgTrigger.Copy, Categories = Cs2Config.Categories.ToList() }, "c"); }),
            ("só com as teclas com visto", x => { x.Def.ConfigCategories = new() { "binds" }; x.Loja.Push(x.Job(S, X), "c"); x.Loja.Push(x.Job(S, X, CfgTrigger.Closed, Cs2Config.Categories), "d"); }),
        })
        {
            m = new Mundo();
            m.Corta(m.Job(S, X), CfgPart.Machine);
            faz(m);
            m.Abre();
            check($"Cortes: depois de {caminho}, as teclas que a cópia cortada escreveu não contam como mudança no jogo", m.De(X) == De1 && m.Marca(X) == null && m.Loja.PickLatest(m.Contas) == S && m.Loja.Changed(X) == null,
                $"{m.De(X)} {m.Loja.PickLatest(m.Contas)?[^1]} {m.Loja.Changed(X)}");
        }

        // O caso completo: só as teclas com visto na cópia que acaba, o visto posto outra vez, e o CS2 fecha sem ninguém jogar
        m = new Mundo();
        m.PoeMarca(X, new JsonObject { ["At"] = "2026-12-22T10:00:00", ["Before"] = Shas(2), ["Writes"] = new JsonObject { ["Keys"] = Sha(CfgPart.Keys, 1) } });
        m.Poe(X, CfgPart.Keys, Texto(CfgPart.Keys, 1), DateTime.Now);
        m.Def.ConfigCategories = new() { "binds" };
        m.Fecha();
        var acabada = m.Marca(X) == null;
        m.Def.ConfigCategories = Cs2Config.Categories.ToList();
        m.Abre();
        m.Fecha();
        check("Cortes: acabada só com as teclas com visto, e com os vistos postos outra vez, nenhuma conta recebe nada dela", acabada && m.Todas() == $"{De1} | {De1} | {De1} | {De1}", $"{acabada} {m.Todas()}");

        // O que não é da app nem desta cópia é da pessoa, e continua a contar como mudança dela quando a parte sai da marca: a sensibilidade
        // mudada no jogo, com uma cópia só da mira (que já lá estava igual)
        m = new Mundo();
        m.Poe(X, CfgPart.Convars, Texto(CfgPart.Convars, 9, mira: 1), DateTime.Now);
        m.Def.ConfigCategories = new() { "crosshair" };
        m.PoeMarca(X, new JsonObject { ["At"] = "2026-12-22T10:00:00", ["Before"] = Shas(2), ["Writes"] = new JsonObject { ["Convars"] = Sha(CfgPart.Convars, 1) } });
        r = m.Loja.Push(m.Job(S, X, CfgTrigger.Copy), "c");
        check("Cortes: uma mudança da pessoa numa parte que sai da marca continua a contar como dela", r.Outcome == CfgOutcome.Same && m.Marca(X) == null && m.Loja.PickLatest(m.Contas) == X && m.De(X).Contains("S9"),
            $"{r.Outcome} {m.Loja.PickLatest(m.Contas)?[^1]} {m.De(X)}");
        // e a da conta de onde a pessoa copia, também
        m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Joga(X);
        m.Loja.Push(m.Job(X, O, CfgTrigger.Copy), "c");
        check("Cortes: no Copy a partir dela, só o que a app escreveu passa a ser da app", m.Marca(X) == null && m.Loja.State.Written[X].Keys.Order().SequenceEqual(new[] { "Keys", "Video" }) && m.Loja.PickLatest(new[] { S, X }) == X,
            string.Join(",", m.Loja.State.Written.GetValueOrDefault(X)?.Keys.ToList() ?? new()));
        // uma parte igual ao que esta cópia ia escrever, mas diferente do que a cortada escrevia
        m = new Mundo();
        m.Corta(m.Job(O, X), CfgPart.Machine);
        foreach (var p in Partes) m.Poe(X, p, Texto(p, 1), DateTime.Now);
        r = m.Loja.Push(m.Job(S, X, CfgTrigger.Copy), "c");
        check("Cortes: o que já está como esta cópia ia escrever também passa a ser da app", r.Outcome == CfgOutcome.Same && m.Marca(X) == null && m.Loja.Changed(X) == null, $"{r.Outcome} {m.Loja.Changed(X)}");
    }

    static JsonObject Shas(int n) => new(Partes.Select(p => new KeyValuePair<string, JsonNode>(p.ToString(), Sha(p, n))));

    // ---------------- as cópias da nuvem (o "_lastclouded" e o "remote") de uma parte cujo ficheiro já está igual

    static void Nuvem(Action<string, bool, string> check)
    {
        var (local, ultima, remoto) = Cs2Config.PathsOf(CfgPart.Keys);
        string F(Mundo m, string id, string rel) => Path.Combine(m.Ud, Cs2Config.Id32(id), "730", rel);
        Mundo NaNuvem()
        {
            var m = new Mundo();
            var n = 0;
            foreach (var id in m.Contas)
            {
                n++;
                Directory.CreateDirectory(Path.GetDirectoryName(F(m, id, remoto))!);
                File.WriteAllText(F(m, id, "remotecache.vdf"), "\"730\"\n{\n}\n");
                File.WriteAllText(F(m, id, ultima), Texto(CfgPart.Keys, n));
                File.WriteAllText(F(m, id, remoto), Cs2Config.Lf(Texto(CfgPart.Keys, n)));
            }
            return m;
        }
        string Tres(Mundo m, string id) => string.Join(" ", new[] { local, ultima, remoto }.Select(r => File.ReadAllText(F(m, id, r)) is var t && t.Contains("say 1") ? "1" : t.Contains("say 2") ? "2" : "?"));
        foreach (var (onde, preso, ficou) in new[] { ("entre o ficheiro e o _lastclouded", ultima, "1 2 2"), ("entre o _lastclouded e o remote", remoto, "1 1 2") })
        {
            var m = NaNuvem();
            m.Corta(m.Job(S, X), F(m, X, preso));
            var corte = Tres(m, X);
            m.Fecha();
            check($"Cortes: morte {onde}, a cópia seguinte acerta as cópias da nuvem das teclas já iguais", corte == ficou && Tres(m, X) == "1 1 1" && m.De(X) == De1 && m.Marca(X) == null, $"{corte} -> {Tres(m, X)}");
            check($"Cortes: e com as linhas de cada uma ({onde})", File.ReadAllText(F(m, X, ultima)) == Texto(CfgPart.Keys, 1) && File.ReadAllText(F(m, X, remoto)) == Cs2Config.Lf(Texto(CfgPart.Keys, 1)), "");

            // tudo o resto já igual: a cópia não escreve config nenhuma, só as acerta
            m = NaNuvem();
            m.Corta(m.Job(S, X), F(m, X, preso));
            foreach (var p in Partes.Where(p => p != CfgPart.Keys)) m.Poe(X, p, Texto(p, 1));
            foreach (var r in new[] { Cs2Config.PathsOf(CfgPart.Convars).LastClouded, Cs2Config.PathsOf(CfgPart.Convars).Remote }) File.WriteAllText(F(m, X, r), Cs2Config.Lf(Texto(CfgPart.Convars, 1)));
            var igual = m.Loja.Push(m.Job(S, X), "c");
            check($"Cortes: morte {onde}, uma cópia que encontra tudo igual também as acerta", igual.Outcome == CfgOutcome.Same && Tres(m, X) == "1 1 1" && m.Marca(X) == null && m.Loja.Backups().Any(b => b.SteamId == X && b.Files.Contains(remoto)), $"{igual.Outcome} {Tres(m, X)}");

            // um Copy a partir dela: a conta dela só muda nestes dois, com cópia de segurança, e o Undo do Copy não lhe mexe
            m = NaNuvem();
            m.Corta(m.Job(S, X), F(m, X, preso));
            var dela = m.De(X);
            m.Copy(X, O);
            check($"Cortes: morte {onde}, um Copy a partir da conta acerta as dela, com cópia de segurança", Tres(m, X) == "1 1 1" && m.De(X) == dela && m.De(O) == dela && m.Marca(X) == null
                && m.Loja.Backups().Count(b => b.SteamId == X && b.Files.All(f => f == ultima || f == remoto)) == 1, $"{Tres(m, X)} {m.De(X)}");
            m.Loja.UndoLast("u");
            check($"Cortes: e o Undo desse Copy não as volta atrás ({onde})", Tres(m, X) == "1 1 1" && m.De(O) == De3, $"{Tres(m, X)} {m.De(O)}");
        }

        // Só de leitura: fica como está e não prende a marca
        var l = NaNuvem();
        l.Corta(l.Job(S, X), F(l, X, ultima));
        File.SetAttributes(F(l, X, remoto), FileAttributes.ReadOnly);
        l.Fecha();
        check("Cortes: uma cópia da nuvem só de leitura fica como está e não prende a marca", Tres(l, X) == "1 1 2" && l.Marca(X) == null && l.De(X) == De1, Tres(l, X));
        File.SetAttributes(F(l, X, remoto), FileAttributes.Normal);

        // Sem marca nada muda: com o ficheiro igual, os da nuvem ficam como estão
        l = NaNuvem();
        l.Poe(X, CfgPart.Keys, Texto(CfgPart.Keys, 1));
        l.Loja.Push(l.Job(S, X), "c");
        check("Cortes: sem marca, as cópias da nuvem de um ficheiro já igual não se mexem", Tres(l, X) == "1 2 2" && l.De(X) == De1, Tres(l, X));
    }

    // ---------------- os vistos de What to copy

    static void Vistos(Action<string, bool, string> check)
    {
        // Uma cópia só de algumas partes tira só essas
        var m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Video);
        m.Loja.Push(m.Job(S, X, CfgTrigger.Copy, "binds", "video"), "p1");
        check("Cortes: uma cópia só das teclas e do vídeo não tira a marca, e deixa por fazer só o que falta", Partido(m.Marca(X), "Writes") == "Convars:1 Machine:1" && Partido(m.Marca(X), "Before") == "Keys:1 Convars:2 Video:1 Machine:2",
            m.Marca(X)?.ToJsonString() ?? "sem marca");
        check("Cortes: e as partes já feitas não contam como mudança", m.Loja.PickLatest(m.Contas) == S, "");
        m.Loja.Push(m.Job(S, X, CfgTrigger.Copy, "crosshair", "game", "hud"), "p2");
        check("Cortes: com o resto copiado, sai", m.Marca(X) == null && m.De(X) == De1, m.De(X));

        // O que falta não tem visto: a marca não conta. Voltar a pôr o visto volta a contar
        m = new Mundo();
        m.Corta(m.Job(S, X, CfgTrigger.Closed, "video", "hud"), CfgPart.Machine);
        m.Def.ConfigCategories = new() { "binds" };
        m.Poe(X, CfgPart.Keys, Texto(CfgPart.Keys, 9), DateTime.Now);
        m.Fecha();
        check("Cortes: sem visto no que ficou a meio, a marca não conta (as teclas mudadas passam às outras)", m.Todas(S, O, P) == "K9 S1 X1 V1 M1 | K9 S3 X3 V3 M3 | K9 S4 X4 V4 M4" && m.Marca(X) != null, m.Todas());
        m.Def.ConfigCategories = Cs2Config.Categories.ToList();
        m.Poe(X, CfgPart.Video, Texto(CfgPart.Video, 9), DateTime.Now);
        m.Fecha();
        check("Cortes: com o visto outra vez, volta a contar", !m.Todas(S, O, P).Contains("V9") && m.De(X).Contains("V9") && !m.De(O).Contains("V1"), m.Todas());

        // Mudou no jogo só uma parte sem visto: não pára nada. Com o visto posto, a mudança passa a contar
        m = new Mundo();
        m.Def.ConfigCategories = new() { "binds", "crosshair", "game", "hud" };
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Poe(X, CfgPart.Video, Texto(CfgPart.Video, 9), DateTime.Now);
        var naHora = m.Todas(S, O, P);
        m.Def.ConfigCategories = Cs2Config.Categories.ToList();
        m.Fecha();
        check("Cortes: com o visto posto no vídeo, a mudança no vídeo passa a contar (nada se copia)", m.Todas(S, O, P) == naHora && m.De(X).Contains("V9"), m.Todas());
        m.Def.ConfigCategories = new() { "binds", "crosshair", "game", "hud" };
        m.Fecha();
        check("Cortes: uma mudança só numa parte sem visto não pára a sincronização", m.De(X) == "K1 S1 X1 V9 M1" && m.De(O) == "K1 S1 X1 V3 M1" && m.Marca(X) == null, m.Todas());

        // A mira e o jogo estão no mesmo ficheiro. Só com a mira com visto, copiar a mira chega
        m = new Mundo();
        m.Def.ConfigCategories = new() { "binds", "crosshair" };
        m.Corta(m.Job(S, X), CfgPart.Convars);
        m.Joga(X);
        m.Copy(X, O);
        check("Cortes: só com a mira com visto, um Copy da mira tira a marca", m.Marca(X) == null && m.De(O) == "K1 S3 X77 V3 M3", m.De(O));
        // Com os dois com visto, um Copy com menos categorias do que os vistos não chega
        m = new Mundo();
        m.Corta(m.Job(S, X, CfgTrigger.Closed, "crosshair", "game", "binds"), CfgPart.Convars);
        m.Loja.Push(m.Job(S, X, CfgTrigger.Copy, "crosshair", "binds"), "p");
        check("Cortes: com a mira e o jogo com visto, um Copy só da mira não tira a marca", Partido(m.Marca(X), "Writes") == "Convars:1" && m.De(X) == "K1 S2 X1 V2 M2", m.Marca(X)?.ToJsonString() ?? "sem marca");
        m.Fecha();
        check("Cortes: e a mira posta por esse Copy não conta como mudança no jogo", m.De(X) == De1 && m.Marca(X) == null, m.De(X));

        // Os vistos mudam entre o corte e o Copy: cortada com a mira e o jogo, a pessoa tira o jogo, faz Copy e volta a pô-lo
        foreach (var jogou in new[] { false, true })
        {
            m = new Mundo();
            m.Corta(m.Job(S, X), CfgPart.Convars);
            if (jogou) m.Joga(X);
            m.Def.ConfigCategories = new() { "binds", "crosshair", "video", "hud" };
            m.Copy(X, O);
            m.Def.ConfigCategories = Cs2Config.Categories.ToList();
            m.Abre();
            var ultima = m.Loja.PickLatest(new[] { S, X, P });
            check($"Cortes: vistos mudados entre o corte e o Copy ({(jogou ? "mudou a mira no jogo" : "sem jogar")}): a mudança dela fica, e a metade não passa por última mudança",
                m.Marca(X) == null && ultima == (jogou ? X : S) && m.De(X).Contains(jogou ? "X77" : "X2") && m.De(O).Contains(jogou ? "X77" : "X2"), $"{ultima} {m.Todas()}");
        }
    }

    // ---------------- as escritas da própria app na conta a meio: max ping, mira, look de pro

    static void EscritasDaApp(Action<string, bool, string> check)
    {
        var mira = ProLook.Find("ropz").Code;
        foreach (var (nome, parte, faz) in new (string, CfgPart, Action<Mundo>)[]
        {
            ("o max ping", CfgPart.Machine, m => m.Loja.ApplyMaxPing(60, new[] { X }, "e")),
            ("uma mira", CfgPart.Convars, m => m.Loja.ApplyCrosshair(mira, new[] { X }, "e")),
            ("o look de um pro", CfgPart.Convars, m => m.Loja.ApplyPro(ProLook.Find("donk"), new[] { X }, "e")),
        })
        {
            string Agora(Mundo m) => Cs2Config.SettingsSha(parte, m.Le(X, parte));
            // antes dela, a parte tinha o que lá estava
            var m = new Mundo();
            m.Corta(m.Job(S, X), CfgPart.Video);
            var antes = Agora(m);
            faz(m);
            var k = m.Marca(X);
            check($"Cortes: {nome} numa parte por copiar entra no antes, e a marca fica", Agora(m) != antes && k?["Before"]?[parte.ToString()]?.ToString() == Agora(m) && k["Writes"]?[parte.ToString()]?.ToString() == Sha(parte, 1), k?.ToJsonString() ?? "sem marca");
            m.Fecha();
            check($"Cortes: {nome} posto pela app não conta como mudança da pessoa (o fecho seguinte acaba tudo)", m.De(O) == De1 && m.Marca(X) == null, m.Todas());

            // a parte já tinha sido copiada
            m = new Mundo();
            m.Corta(m.Job(S, X), parte == CfgPart.Machine ? CfgPart.Convars : CfgPart.Video);
            if (parte == CfgPart.Convars) { m.Poe(X, parte, Texto(parte, 1), DateTime.Now); }
            faz(m);
            k = m.Marca(X);
            check($"Cortes: {nome} numa parte já copiada entra no que a cópia escreveu, e a marca fica", k?["Writes"]?[parte.ToString()]?.ToString() == Agora(m) && k["Before"]?[parte.ToString()]?.ToString() == Sha(parte, 2), k?.ToJsonString() ?? "sem marca");

            // a parte já tinha mudado no jogo
            m = new Mundo();
            m.Corta(m.Job(S, X), CfgPart.Video);
            m.Poe(X, parte, Texto(parte, 9), DateTime.Now);
            faz(m);
            var dela = m.De(X);
            m.Fecha();
            check($"Cortes: {nome} numa parte mudada no jogo não apaga a mudança: continua a contar", m.De(X) == dela && m.Todas(S, O, P) == $"{De1} | {De3} | {De4}" && m.Marca(X) != null, m.Todas());

            // Numa conta sem marca não há marca nenhuma, nem durante a escrita: é um só ficheiro, que fica velho ou novo. A app morta antes ou
            // depois dele: em Latest, a conta que a pessoa mudou por último continua a passar às outras; em main, a principal também
            foreach (var depois in new[] { false, true })
            {
                m = new Mundo();
                m.Poe(X, CfgPart.Keys, Texto(CfgPart.Keys, 9), DateTime.Now);
                m.Morre(x => faz(x), X, parte, depois);
                m.Fecha();
                check($"Cortes: {nome} cortado {(depois ? "depois" : "antes")} do ficheiro não perde a mudança da pessoa nessa conta (Latest change wins)", m.Todas(S, O, P).Split(" | ").All(c => c.StartsWith("K9 ")) && m.Marca(X) == null, m.Todas());

                m = new Mundo(CfgMode.Main);
                m.Def.ConfigMainId = X;
                m.Morre(x => faz(x), X, parte, depois);
                m.Entra(O, S);
                check($"Cortes: {nome} cortado {(depois ? "depois" : "antes")} do ficheiro na conta principal não pára a sincronização", m.De(O).StartsWith("K2 ") && m.Marca(X) == null, m.De(O));
            }
        }

        // cobre todos os vistos do ficheiro e mesmo assim não solta: não traz o que faltou
        var t = new Mundo();
        t.Def.ConfigCategories = new() { "hud" };
        t.Corta(t.Job(S, X), CfgPart.Machine);
        t.PoeMarca(X, new JsonObject { ["At"] = "2026-12-22T10:00:00", ["Before"] = Shas(2), ["Writes"] = new JsonObject { ["Machine"] = Sha(CfgPart.Machine, 1) } });
        t.Loja.ApplyMaxPing(60, new[] { X }, "e");
        var mp = t.Marca(X) != null;
        t.Def.ConfigCategories = new() { "crosshair" };
        t.PoeMarca(X, new JsonObject { ["At"] = "2026-12-22T10:00:00", ["Before"] = Shas(2), ["Writes"] = new JsonObject { ["Convars"] = Sha(CfgPart.Convars, 1) } });
        t.Loja.ApplyCrosshair(mira, new[] { X }, "e");
        var mi = t.Marca(X) != null;
        t.Def.ConfigCategories = new() { "crosshair", "game" };
        t.Loja.ApplyPro(ProLook.Find("donk"), new[] { X }, "e");
        check("Cortes: o max ping, a mira e o look de pro nunca tiram a marca, mesmo sem mais vistos no ficheiro", mp && mi && t.Marca(X) != null, $"{mp} {mi} {t.Marca(X) != null}");
        t.Loja.Push(t.Job(S, X, CfgTrigger.Copy), "c");
        check("Cortes: uma cópia de outra conta com os mesmos vistos tira", t.Marca(X) == null, "");
    }

    // ---------------- Restore

    static void Restauro(Action<string, bool, string> check)
    {
        // A cópia de segurança da cópia cortada, reposta inteira: a conta está como estava
        var m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        var b = m.Loja.Backups().First(x => x.SteamId == X);
        m.Loja.Restore(b, "r");
        check("Cortes: repor a cópia de segurança inteira tira a marca, e a conta não passa por última mudada", m.De(X) == De2 && m.Marca(X) == null && m.Loja.PickLatest(m.Contas) == S, m.De(X));

        // Uma cópia de segurança com só uma parte não chega
        m = new Mundo();
        m.Loja.Push(m.Job(O, X, CfgTrigger.Copy, "binds"), "so-teclas");
        var so = m.Loja.Backups().First(x => x.SteamId == X);
        m.Corta(m.Job(S, X), CfgPart.Machine);
        m.Loja.Restore(m.Loja.Backups().First(x => x.Dir == so.Dir), "r");
        check("Cortes: repor uma cópia de segurança só das teclas não tira a marca", m.De(X).StartsWith("K2 ") && Partido(m.Marca(X), "Writes") == "Convars:1 Video:1 Machine:1", m.Marca(X)?.ToJsonString() ?? "sem marca");
        m.Fecha();
        check("Cortes: e as teclas repostas não contam como mudança no jogo", m.De(X) == De1 && m.De(O) == De1, m.Todas());

        // Um restauro cortado a meio
        m = new Mundo();
        m.Loja.Push(m.Job(S, X), "c");
        b = m.Loja.Backups().First(x => x.SteamId == X);
        var velho = JsonNode.Parse(File.ReadAllText(m.Estado))!.AsObject();
        using (new FileStream(Path.Combine(m.Ud, Cs2Config.Id32(X), "730", Cs2Config.PathsOf(CfgPart.Convars).Local), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            try { m.Loja.Restore(b, "r"); } catch (IOException) { }
        var marca = m.Marca(X);
        m.Joga(X);
        m.Abre();
        m.Fecha();
        check("Cortes: um restauro cortado a meio também marca a conta, e ela não passa às outras", marca != null && m.Todas(S, O, P) == $"{De1} | {De3} | {De4}", $"{marca?.ToJsonString() ?? "sem marca"} {m.Todas()}");

        // Uma conta nova (sem ficheiros antes da cópia) reposta: os ficheiros saem e não fica marca
        m = new Mundo();
        m.Contas.Add(N);
        Directory.CreateDirectory(Path.Combine(m.Ud, Cs2Config.Id32(N), "730"));
        m.Loja.Push(m.Job(S, N), "c");
        m.Loja.Restore(m.Loja.Backups().First(x => x.SteamId == N), "r");
        check("Cortes: repor uma conta que não tinha ficheiros tira-os e não deixa marca", m.De(N) == "K- S- X- V- M-" && m.Marca(N) == null, m.De(N));
        m.Loja.UndoLast("u");
        check("Cortes: o Undo last sync continua a funcionar sem deixar marcas", m.De(N) == De1 && m.Marca(N) == null, m.De(N));
    }

    // ---------------- o state.json entre versões

    /// <summary>O estado como a versão anterior o conhece: sem o campo novo.</summary>
    sealed class EstadoDeAntes
    {
        public List<string> Known { get; set; }
        public Dictionary<string, Dictionary<string, string>> Written { get; set; } = new();
        public List<CfgJob> Pending { get; set; } = new();
        public string LastSyncId { get; set; }
        public DateTime? LastSyncAt { get; set; }
    }

    static void Formato(Action<string, bool, string> check)
    {
        // Da versão anterior: sem o campo
        var m = new Mundo();
        check("Cortes: um state.json sem marcas não ganha o campo", !File.ReadAllText(m.Estado).Contains("\"Cut\""), "");
        m.Fecha();
        check("Cortes: e a sincronização corre como antes", m.Todas() == $"{De1} | {De1} | {De1} | {De1}" && !File.ReadAllText(m.Estado).Contains("\"Cut\""), m.Todas());

        // A versão anterior lê o ficheiro com a marca, e ao gravar apaga-a
        m = new Mundo();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        var lido = Store.Load<EstadoDeAntes>(m.Estado, () => null);
        var tinha = m.Marca(X) != null;
        Store.Save(m.Estado, lido);
        m.Abre();
        check("Cortes: a versão anterior abre o ficheiro com a marca, e o que ela grava abre aqui", tinha && lido?.Known?.Count == 4 && m.Marca(X) == null && m.Loja.State.Known.Count == 4, "");

        // Uma marca de uma conta que já não existe em lado nenhum
        m = new Mundo();
        m.PoeMarca("76561198000000999", new JsonObject { ["At"] = "2026-12-22T10:00:00", ["Before"] = Shas(2), ["Writes"] = Shas(1) });
        m.Fecha();
        check("Cortes: a marca de uma conta que já não existe não muda nada, e fica", m.Todas() == $"{De1} | {De1} | {De1} | {De1}" && m.Marca("76561198000000999") != null, m.Todas());

        // Entradas estragadas: a conta nunca é origem, não prende as outras, e o resto do ficheiro lê-se
        foreach (var (que, json) in new[] { ("um número", "5"), ("vazia", "{}"), ("null", "null"), ("sem o Before", "{\"Writes\":{\"Keys\":\"AA\"}}"), ("sem partes no Writes", "{\"Before\":{},\"Writes\":{}}"),
            ("com uma parte que não existe", "{\"Before\":{},\"Writes\":{\"Sound\":\"AA\"}}"), ("com um SHA que é um número", "{\"Before\":{},\"Writes\":{\"Keys\":4}}") })
        {
            m = new Mundo();
            m.PoeMarca(X, JsonNode.Parse(json));
            m.Joga(X);
            var antes = m.De(X);
            var log = m.Fecha();
            check($"Cortes: uma entrada estragada ({que}) não prende as outras, a conta nunca é a origem e não se perde a mudança nela",
                m.Todas(S, O, P) == $"{De1} | {De1} | {De1}" && m.De(X) == antes && log.Contains("contaX not changed"), $"{m.Todas()} {log}");
            check($"Cortes: a entrada estragada ({que}) fica como estava, e o resto do ficheiro também", File.ReadAllText(m.Estado).Contains("\"Cut\"") && m.Abre().State.Known?.Count == 4, "");
            m.Copy(S, X);
            check($"Cortes: um Copy resolve a entrada estragada ({que})", m.De(X) == De1 && !File.ReadAllText(m.Estado).Contains("\"Cut\""), m.De(X));
        }
        foreach (var json in new[] { "7", "[]", "null", "{}", "\"x\"" })
        {
            m = new Mundo();
            var j = JsonNode.Parse(File.ReadAllText(m.Estado))!.AsObject();
            j["Cut"] = JsonNode.Parse(json);
            File.WriteAllText(m.Estado, j.ToJsonString());
            m.Abre();
            m.Fecha();
            check($"Cortes: um campo Cut que não é uma lista de marcas ({json}) ignora-se", m.Loja.State.Known?.Count == 4 && m.Todas() == $"{De1} | {De1} | {De1} | {De1}", m.Todas());
        }
    }

    // ---------------- a linha na página Configs

    static void LinhaNaPagina(Action<string, bool, string> check)
    {
        var m = new Mundo();
        var antes = m.Linha();
        m.Corta(m.Job(S, X), CfgPart.Machine);
        var meio = m.Linha();
        m.Joga(X);
        var espera = m.Linha();
        check("Cortes: a página Configs diz qual conta mudou no jogo depois do corte, só enquanto a sincronização espera", antes == "" && meio == ""
            && espera == "Sync is paused: a copy to contaX was cut short, then contaX's settings changed in CS2. Use Copy to pick the config to keep.", $"{antes} | {meio} | {espera}");
        // Um ficheiro que não se consegue ler também pára a sincronização, mas ninguém viu que mudou: a página não o diz
        var ilegivel = new Mundo();
        ilegivel.Corta(ilegivel.Job(S, X), CfgPart.Machine);
        ilegivel.Poe(X, CfgPart.Convars, new string(' ', 1024 * 1024 + 1));
        var porLer = ilegivel.Linha();
        ilegivel.Def.StreamerMode = true;
        check("Cortes: com um ficheiro por ler, a página não diz que as definições mudaram", porLer == "Sync is paused: a copy to contaX was cut short. Use Copy to pick the config to keep."
            && ilegivel.Linha() == "Sync is paused: a copy to an account was cut short. Use Copy to pick the config to keep.", porLer);
        // A pessoa jogou com a página aberta atrás do jogo: a linha entra quando o CS2 fecha, sem sair da página e voltar
        string fechada = m.LinhaAoFechar(false), aberta = m.LinhaAoFechar(true);
        check("Cortes: com a página Configs aberta, a linha aparece quando o CS2 fecha e a sincronização pára", fechada == "" && aberta == espera, $"{fechada} | {aberta}");
        m.Def.StreamerMode = true;
        var escondida = m.Linha();
        check("Cortes: com o Hide usernames, a linha não mostra o nome", escondida == "Sync is paused: a copy to an account was cut short, then its settings changed in CS2. Use Copy to pick the config to keep.", escondida);
        m.Def.StreamerMode = false;
        m.Def.ConfigCategories = new() { "binds" };
        m.Copy(S, X);   // só as teclas: o resto continua a meio, mas sem visto
        var semVisto = m.Linha();
        m.Def.ConfigCategories = Cs2Config.Categories.ToList();
        var comVisto = m.Linha();
        m.Copy(S, X);
        check("Cortes: a linha segue os vistos e sai com o Copy", semVisto == "" && comVisto == espera && m.Linha() == "", $"{semVisto} | {comVisto} | {m.Linha()}");

        m = new Mundo(CfgMode.Main);
        m.Def.ConfigMainId = X;
        m.Corta(m.Job(S, X, CfgTrigger.Copy), CfgPart.Machine);
        espera = m.Linha();
        m.Def.StreamerMode = true;
        escondida = m.Linha();
        check("Cortes: com a principal a meio, a página diz que é ela", espera == "Sync is paused: a copy to contaX, your main account, was cut short. Use Copy to pick the config to keep."
            && escondida == "Sync is paused: a copy to your main account was cut short. Use Copy to pick the config to keep.", $"{espera} | {escondida}");
        m.Def.StreamerMode = false;
        // Só a principal na lista: as linhas das outras contas pedem as cores da app, que aqui não há
        m.Contas.RemoveAll(i => i != X);
        var pagina = m.LinhaNaVisita();
        check("Cortes: a página Configs mostra a linha ao encher-se, e um clique nos vistos volta a decidi-la", pagina == (espera, "", null), pagina.ToString());
        m.Contas.Clear();
        m.Contas.AddRange(new[] { S, X, O, P });
        m.Contas.Remove(X);   // escondida em Accounts: sai da lista da janela e continua a ser a principal
        var log = m.Entra(O, S);
        var foraDaLista = m.Linha();
        check("Cortes: com a principal a meio e escondida, a sincronização pára e a página diz porquê, sem o nome dela", log.Contains("nothing was copied") && m.De(O) == De3 && foraDaLista == escondida, $"{log} | {foraDaLista}");
        m.Contas.Insert(1, X);
        // A lista não promete a sincronização no próximo login enquanto ela espera, e volta a prometê-la logo que deixa de esperar
        string Estado(string s) { m.Linhas = new() { new CfgAccountRow { StatusText = s } }; m.Linha(); return m.Linhas[0].StatusText; }
        const string NoLogin = "Differs · syncs at next login";
        var parada = Estado(NoLogin);
        var igual = Estado("Synced");
        m.Linhas = new() { new CfgAccountRow { StatusText = NoLogin } };
        var avisou = 0;
        m.Linhas[0].PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CfgAccountRow.StatusText)) avisou++; };
        m.Linha();
        m.Def.ConfigMainId = S;
        m.Linha();
        check("Cortes: enquanto a sincronização espera, a lista diz que ela espera em vez de prometer o próximo login",
            parada == "Differs · sync paused" && igual == "Synced" && m.Linhas[0].StatusText == NoLogin && avisou == 2, $"{parada} | {igual} | {m.Linhas[0].StatusText} | {avisou}");
        m.Def.ConfigMainId = S;
        var outra = m.Linha();
        m.Def.ConfigMode = CfgMode.Off;
        check("Cortes: com outra principal ou com a Sync desligada, não há linha", outra == "" && m.Linha() == "", $"{outra} | {m.Linha()}");

        var maus = new List<string>();
        string[] frases =
        {
            "Sync is paused: a copy to {0} was cut short, then {0}'s settings changed in CS2. Use Copy to pick the config to keep.",
            "Sync is paused: a copy to an account was cut short, then its settings changed in CS2. Use Copy to pick the config to keep.",
            "Sync is paused: a copy to {0} was cut short. Use Copy to pick the config to keep.",
            "Sync is paused: a copy to an account was cut short. Use Copy to pick the config to keep.",
            "Sync is paused: a copy to {0}, your main account, was cut short. Use Copy to pick the config to keep.",
            "Sync is paused: a copy to your main account was cut short. Use Copy to pick the config to keep.",
        };
        var linguas = Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src", "Lang"), "*.json").Where(f => !f.EndsWith("countries.json")).ToList();
        foreach (var f in linguas)
        {
            var d = JsonNode.Parse(File.ReadAllText(f))!.AsObject();
            foreach (var k in frases)
                if (d[k]?.ToString() is not string t || t.Contains("{0}") != k.Contains("{0}") || !t.Contains(d["Copy"]!.ToString())) maus.Add($"{Path.GetFileName(f)}: {k[..40]}");
        }
        check("Cortes: as quatro frases estão nas 6 línguas, com o nome do botão Copy de cada uma", linguas.Count == 6 && maus.Count == 0, string.Join(" | ", maus));
    }

    // ---------------- um ficheiro nunca fica cortado a meio

    static void FicheiroCortado(Action<string, bool, string> check)
    {
        // Um temporário esquecido, cheio de zeros ou cortado, de uma morte a meio da escrita: não conta como mudança da pessoa
        foreach (var (que, lixo) in new[] { ("cortado", new string('x', 20)), ("a zeros", new string('\0', 200)) })
        {
            var m = new Mundo();
            m.Corta(m.Job(S, X), CfgPart.Machine);
            var tmp = Path.Combine(m.Ud, Cs2Config.Id32(X), "730", Cs2Config.PathsOf(CfgPart.Machine).Local + ".srt-tmp");
            File.WriteAllText(tmp, lixo);
            m.Fecha();
            check($"Cortes: um temporário esquecido {que} não conta como mudança, e a cópia seguinte leva-o", m.Todas() == $"{De1} | {De1} | {De1} | {De1}" && !File.Exists(tmp), m.Todas());
        }

        // A cópia de segurança está inteira antes da primeira escrita na conta (a escrita do primeiro ficheiro falha: só ficou a cópia)
        var c = new Mundo();
        using (new FileStream(Path.Combine(c.Ud, Cs2Config.Id32(X), "730", Cs2Config.PathsOf(CfgPart.Keys).Local), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            try { c.Loja.Push(c.Job(S, X), "c"); } catch (IOException) { }
        var copia = c.Loja.Backups().FirstOrDefault(x => x.SteamId == X);
        check("Cortes: a cópia de segurança está inteira antes da primeira escrita na conta", c.De(X) == De2 && copia?.Files.Count == 4
            && Partes.All(p => File.ReadAllText(Path.Combine(copia.Dir, Cs2Config.PathsOf(p).Local)) == Texto(p, 2)), copia?.Files.Count.ToString() ?? "sem cópia");
        var loja = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "Steam", "Cs2Configs.cs"));
        var guarda = loja[loja.IndexOf("    void Backup(string steamId", StringComparison.Ordinal)..];
        check("Cortes: e vai para o disco antes de a escrita começar", guarda.IndexOf("Flush(flushToDisk: true)", StringComparison.Ordinal) is > 0 and var i1 && i1 < guarda.IndexOf("backup.json", StringComparison.Ordinal), "");

        // Enquanto o ficheiro novo não está inteiro no disco, o que se lê pelo nome é o velho inteiro: a troca é um só passo.
        // Um leitor lê-o sem parar durante as escritas e nunca vê outra coisa que não um dos dois textos
        var w = new Mundo();
        var f = Path.Combine(w.Ud, Cs2Config.Id32(X), "730", Cs2Config.PathsOf(CfgPart.Convars).Local);
        var a = new string('a', 300_000);
        var b = new string('b', 300_000);
        SafeFile.Write(f, System.Text.Encoding.ASCII.GetBytes(a));
        var maus = 0;
        var lidos = 0;
        var fim = false;
        var t = new Thread(() =>
        {
            while (!Volatile.Read(ref fim))
                try
                {
                    using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var texto = new StreamReader(s).ReadToEnd();
                    lidos++;
                    if (texto != a && texto != b) maus++;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        });
        t.Start();
        for (var i = 0; i < 40; i++) try { SafeFile.Write(f, System.Text.Encoding.ASCII.GetBytes(i % 2 == 0 ? b : a)); } catch (IOException) { }
        Volatile.Write(ref fim, true);
        t.Join();
        check("Cortes: quem lê um ficheiro durante a escrita vê sempre um texto inteiro, o velho ou o novo", lidos > 0 && maus == 0, $"{lidos} leituras, {maus} cortadas");

        // Todas as escritas nas pastas das contas passam por aí: a escrita vai ao disco antes da troca do nome, e não há outra no ficheiro
        string Fonte(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel));
        var safe = Fonte(Path.Combine("Core", "SafeFile.cs"));
        var corpo = safe[safe.IndexOf("public static void Write(string realDir, string rel, byte[] data)", StringComparison.Ordinal)..];
        int Em(string x) => corpo.IndexOf(x, StringComparison.Ordinal);
        check("Cortes: os dados vão para o disco antes da troca do nome", Em("RandomAccess.Write(h") > 0 && Em("RandomAccess.FlushToDisk(h)") > Em("RandomAccess.Write(h") && Em("Rename(h, path)") > Em("RandomAccess.FlushToDisk(h)"), "");
    }
}
