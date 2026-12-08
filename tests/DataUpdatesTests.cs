using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using SRT;
using SRT.Core;

// Data updates (src/Core/DataUpdates.cs): signed data the app already reads, never software. Each refusal has its own check: a bad
// signature, a bad hash, an older revision, an expired one, a value outside its limits, an unknown key, an unknown field, and every
// name the server never controls. The keys here are made in the test; the project's never comes near the repo.
static class DataUpdatesTests
{
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo }.Concat(p).ToArray())).Replace("\r\n", "\n");
    static byte[] U(string s) => Encoding.UTF8.GetBytes(s);
    static string Hex(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));
    static string Z(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm:ssZ");
    static string Pub(ECDsa k) => Convert.ToBase64String(k.ExportSubjectPublicKeyInfo());
    static string Sign(ECDsa k, byte[] manifest) =>
        DataUpdate.KeyId(Pub(k)) + "." + Convert.ToBase64String(k.SignData(DataUpdate.SignedMessage(manifest), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));

    static string FilesJson(Dictionary<string, byte[]> files) =>
        string.Join(",", files.Select(f => $"{{\"name\":\"{f.Key}\",\"sha256\":\"{Hex(f.Value)}\",\"size\":{f.Value.Length}}}"));

    static byte[] Manifest(long rev, DateTime published, DateTime expires, Dictionary<string, byte[]> files, string min = "1.2.0", string max = "1.2.99", int schema = 1, string extra = "") =>
        U($"{{\"schemaVersion\":{schema},\"revision\":{rev},\"minAppVersion\":\"{min}\",\"maxAppVersion\":\"{max}\",\"publishedAt\":\"{Z(published)}\",\"expiresAt\":\"{Z(expires)}\",\"files\":[{FilesJson(files)}]{extra}}}");

    sealed class FakeSite : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Seen = new();
        public readonly Dictionary<string, byte[]> Files = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Seen.Add(r);
            var name = r.RequestUri!.Segments[^1];
            return Task.FromResult(Files.TryGetValue(name, out var b)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(b) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string[] keys = [Pub(key)];
        var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var v = "1.2.1";
        var flags = U("{\"off\":[{\"what\":\"automations\",\"reason\":{\"en\":\"A Steam change broke them.\",\"pt-BR\":\"Uma mudança do Steam partiu-as.\"},\"from\":\"1.2.0\"}]}");
        var pars = U("{\"server-ask-seconds\":45,\"cs2-max-ping-default\":120,\"flagged-player-ask-seconds\":8}");
        var lists = U("{\"continents\":{\"Kenya\":\"Africa\"},\"countryNames\":{\"KE\":\"Kenya\"},\"cityNames\":{\"Nairobi City\":\"Nairobi\"},\"providers\":[\"Example Cloud\"],\"phoneVendors\":{\"1EBF\":\"Example Phones\"}}");
        var files = new Dictionary<string, byte[]> { ["flags.json"] = flags, ["params.json"] = pars, ["lists.json"] = lists };
        byte[] Good(long rev = 4) => Manifest(rev, now.AddDays(-1), now.AddDays(60), files);
        DataRevision Try(byte[] m, string sig, Dictionary<string, byte[]> f, out string why, string version = null, IReadOnlyList<string> k = null) =>
            DataUpdate.Check(m, sig, f, k ?? keys, version ?? v, now, out why);
        Dictionary<string, byte[]> With(string name, byte[] bytes) => new(files) { [name] = bytes };
        // a file of the revision replaced, with its manifest made again and signed: the signature is good, the content is what's refused
        DataRevision TryFile(string name, string json, out string why)
        {
            var f = With(name, U(json));
            var m = Manifest(4, now.AddDays(-1), now.AddDays(60), f);
            return Try(m, Sign(key, m), f, out why);
        }

        // ---------------------------------------------------------------- A good revision
        var rev = Try(Good(), Sign(key, Good()), files, out var why);
        check("Data: uma revisão bem assinada lê-se (número, chave, flags, números, listas)", rev != null && rev.Revision == 4 && rev.KeyId == DataUpdate.KeyId(keys[0])
            && rev.Content.Off.Single().What == ProjectSwitch.Automations && rev.Content.Params[DataParam.ServerAskSeconds] == 45
            && rev.Content.Continents["Kenya"] == "Africa" && rev.Content.PhoneVendors["1EBF"] == "Example Phones", why);
        check("Data: a linha do Log diz a revisão, a assinatura verificada, o que desliga e os números",
            rev?.Summary(v) is string s1 && s1.Contains("Data revision 4") && s1.Contains("signature verified") && s1.Contains("Automations turned off") && s1.Contains("server-ask-seconds 45"), rev?.Summary(v));
        var fx = System.Text.Json.JsonDocument.Parse(Read("tests", "fixtures", "data-revision.json")).RootElement;
        var fxFiles = fx.GetProperty("files").EnumerateObject().ToDictionary(p => p.Name, p => Convert.FromBase64String(p.Value.GetString()!));
        var node = DataUpdate.Check(Convert.FromBase64String(fx.GetProperty("manifest").GetString()!), fx.GetProperty("signature").GetString(), fxFiles,
            [fx.GetProperty("publicKey").GetString()!], "1.2.1", now, out why);
        check("Data: a revisão assinada pelo tools/data-key.mjs lê-se na app (Node e .NET iguais)", node?.Revision == 3 && node.Content.Off.Single().What == ProjectSwitch.SteamCleanup
            && node.Content.Params[DataParam.Cs2MaxPingDefault] == 120 && node.Content.Providers.Single() == "Example Cloud", why);
        var empty = Manifest(1, now.AddDays(-1), now.AddDays(30), []);
        check("Data: uma revisão sem ficheiros é a dos dados de origem", Try(empty, Sign(key, empty), [], out why) is { Content.ListEntries: 0, Content.Off.Count: 0 }, why);

        // ---------------------------------------------------------------- Each refusal
        check("Data: recusa assinatura má (outra chave com o id da nossa)", Try(Good(), DataUpdate.KeyId(keys[0]) + "." + Sign(other, Good()).Split('.')[1], files, out why) == null
            && why.Contains("isn't the project's"), why);
        var mexido = Good();
        mexido[mexido.Length - 2] = (byte)' ';
        check("Data: recusa o manifesto mudado depois de assinado", Try(mexido, Sign(key, Good()), files, out why) == null && why.Contains("isn't the project's"), why);
        check("Data: recusa chave desconhecida (assinada com uma chave que a versão não traz)", Try(Good(), Sign(other, Good()), files, out why) == null && why.Contains("key this version doesn't know"), why);
        check("Data: sem chave na build não aceita nada", Try(Good(), Sign(key, Good()), files, out why, k: []) == null && why.Contains("no key"), why);
        check("Data: a chave seguinte também serve (troca de chaves)", Try(Good(), Sign(key, Good()), files, out why, k: [Pub(other), keys[0]]) != null, why);
        check("Data: recusa assinatura sem id, com lixo ou com dois pontos", Try(Good(), "abc", files, out _) == null && Try(Good(), "0123456789abcdef.AA.BB", files, out _) == null
            && Try(Good(), "", files, out _) == null && Try(Good(), null, files, out _) == null, "");
        check("Data: recusa hash mau (um ficheiro mudado)", Try(Good(), Sign(key, Good()), With("params.json", U("{\"server-ask-seconds\":46,\"cs2-max-ping-default\":120,\"flagged-player-ask-seconds\":8}")), out why) == null
            && why.Contains("SHA-256"), why);
        check("Data: recusa tamanho diferente do manifesto", Try(Good(), Sign(key, Good()), With("params.json", [.. pars, (byte)' ']), out why) == null && why.Contains("size"), why);
        check("Data: recusa ficheiro em falta", Try(Good(), Sign(key, Good()), new(files.Where(f => f.Key != "lists.json")), out why) == null && why.Contains("missing"), why);
        check("Data: recusa ficheiro que o manifesto não lista", Try(empty, Sign(key, empty), new() { ["flags.json"] = flags }, out why) == null && why.Contains("isn't in the manifest"), why);
        var velho = Manifest(4, now.AddDays(-61), now.AddMinutes(-1), files);
        check("Data: recusa expirado", Try(velho, Sign(key, velho), files, out why) == null && why.Contains("expired"), why);
        var longo = Manifest(4, now, now.AddDays(121), files);
        check("Data: recusa a durar mais de 120 dias", Try(longo, Sign(key, longo), files, out why) == null && why.Contains("longer"), why);
        var futuro = Manifest(4, now.AddDays(3), now.AddDays(30), files);
        check("Data: recusa publicada no futuro", Try(futuro, Sign(key, futuro), files, out why) == null && why.Contains("future"), why);
        var outra = Manifest(4, now.AddDays(-1), now.AddDays(30), files, "1.3.0", "1.3.99");
        check("Data: recusa revisão para outras versões (min e max)", Try(outra, Sign(key, outra), files, out why) == null && why.Contains("for versions"), why);
        check("Data: a versão de desenvolvimento (+dev) conta como a sua", Try(Good(), Sign(key, Good()), files, out why, version: "1.2.1+dev") != null, why);
        var schema2 = Manifest(4, now.AddDays(-1), now.AddDays(30), files, schema: 2);
        check("Data: recusa um schema que a versão não lê", Try(schema2, Sign(key, schema2), files, out why) == null && why.Contains("schema 2"), why);
        var campo = Manifest(4, now.AddDays(-1), now.AddDays(30), files, extra: ",\"note\":\"hi\"");
        check("Data: recusa campo desconhecido no manifesto", Try(campo, Sign(key, campo), files, out why) == null && why.Contains("unknown field note"), why);
        string w1 = null, w2 = null, w3 = null, w4 = null;
        check("Data: recusa campo desconhecido em cada ficheiro", TryFile("flags.json", "{\"off\":[],\"on\":[]}", out w1) == null && w1.Contains("unknown field on")
            && TryFile("params.json", "{\"new-number\":3}", out w2) == null && w2.Contains("unknown field new-number")
            && TryFile("lists.json", "{\"servers\":{}}", out w3) == null && w3.Contains("unknown field servers")
            && TryFile("flags.json", "{\"off\":[{\"what\":\"idle\",\"reason\":\"x\",\"why\":\"y\"}]}", out w4) == null && w4.Contains("unknown field why"), w1 + " | " + w2 + " | " + w3 + " | " + w4);
        check("Data: recusa valor fora dos limites", TryFile("params.json", "{\"server-ask-seconds\":5}", out why) == null && why.Contains("outside 10 to 300"), why);
        check("Data: recusa número com casas decimais ou em texto", TryFile("params.json", "{\"server-ask-seconds\":30.5}", out _) == null && TryFile("params.json", "{\"server-ask-seconds\":\"30\"}", out _) == null, "");
        check("Data: recusa parte que não existe e uma lista com um continente que não é dos sete",
            TryFile("flags.json", "{\"off\":[{\"what\":\"everything\",\"reason\":\"x\"}]}", out _) == null && TryFile("lists.json", "{\"continents\":{\"Kenya\":\"Atlantis\"}}", out _) == null, "");
        check("Data: recusa nomes com links, controlos ou fabricantes sem 4 hex", TryFile("lists.json", "{\"cityNames\":{\"Nairobi\":\"https://x.example\"}}", out _) == null
            && TryFile("lists.json", "{\"cityNames\":{\"Nairobi\":\"a\\nb\"}}", out _) == null && TryFile("lists.json", "{\"phoneVendors\":{\"1ebf\":\"X\"}}", out _) == null, "");
        var nome = Manifest(4, now.AddDays(-1), now.AddDays(30), new() { ["run.ps1"] = U("x") });
        check("Data: recusa um ficheiro que a app não lê (só flags, params e lists)", Try(nome, Sign(key, nome), new() { ["run.ps1"] = U("x") }, out why) == null && why.Contains("isn't a file the app reads"), why);
        var grande = U("{" + new string(' ', DataUpdate.MaxManifest) + "}");
        check("Data: recusa manifesto maior que 16 KB antes de verificar", Try(grande, Sign(key, grande), [], out why) == null && why.Contains("too big"), why);

        // ---------------------------------------------------------------- What the server never controls
        foreach (var (what, name) in new[] { ("protection", "a proteção"), ("kill-switch", "o kill switch"), ("telemetry", "a telemetria"), ("consent", "o consentimento"),
                     ("endpoint", "destinos de envio"), ("url", "links"), ("commands", "comandos"), ("files", "ficheiros"), ("keys", "chaves"), ("public-key", "a chave pública") })
        {
            string a = null, b = null, c = null;
            var ok = TryFile("flags.json", $"{{\"off\":[{{\"what\":\"{what}\",\"reason\":\"x\"}}]}}", out a) == null && a.Contains("never controlled")
                && TryFile("params.json", $"{{\"{what}\":1}}", out b) == null && b.Contains("never controlled")
                && TryFile("lists.json", $"{{\"{what}\":{{}}}}", out c) == null && c.Contains("never controlled");
            var m = Manifest(4, now.AddDays(-1), now.AddDays(30), files, extra: $",\"{what}\":1");
            // "files" is the manifest's own list: given anything else it is refused as such
            ok &= Try(m, Sign(key, m), files, out var d) == null && (d.Contains("never controlled") || what == "files" && d.Contains("files isn't a list"));
            check($"Data: o servidor nunca controla {name} ({what}): recusado nos três ficheiros e no manifesto", ok, a + " | " + b + " | " + c + " | " + d);
        }
        check("Data: nenhum nome proibido está nas listas fechadas (partes, números)", DataUpdate.Never.All(n => !RemoteConfig.Names.ContainsKey(n) && DataUpdate.Params.All(p => p.Name != n)), "");
        var nucleo = string.Join("\n", Read("src", "Core", "DataUpdates.cs").Split('\n').Where(l => !l.TrimStart().StartsWith("//")));
        var proibido = new[] { "Process.Start", "ShellLaunch", "OpenUrl", "Firewall", "Route", "_protOn", "Protection", "KillSwitch", "Restore", "Uninstall", "Broker",
                "Assembly.Load", "Telemetry", "HttpMethod.Post", "Registry", "File.Copy", "Settings." }.Where(nucleo.Contains).ToList();
        check("Data: o núcleo não toca na proteção, rotas, firewall, telemetria, registo, nem corre, abre ou envia nada", proibido.Count == 0, string.Join(", ", proibido));
        check("Data: as chaves de dados são próprias (nunca a das atualizações nem a da configuração)",
            DataUpdate.PublicKeys.All(k => k != Updater.PublicKey && k != RemoteConfig.PublicKey) && !Read("src", "Core", "DataKey.cs").Contains("PRIVATE"), "");

        // ---------------------------------------------------------------- From the site
        var site = new FakeSite();
        var nada = await DataUpdate.Fetch("https://data.example/v1/", keys, v, now, site);
        check("Data: sem nada publicado (404) não é erro: dados de origem", nada == null && site.Seen.Count == 1, site.Seen.Count.ToString());
        site.Files["manifest.json"] = Good();
        site.Files["manifest.sig"] = U(Sign(key, Good()) + "\n");
        foreach (var f in files) site.Files[f.Key] = f.Value;
        site.Seen.Clear();
        var got = await DataUpdate.Fetch("https://data.example/v1/", keys, v, now, site);
        check("Data: lê do site o manifesto, a assinatura e só os ficheiros listados, com GET e o User-Agent da app, sem cookies nem query",
            got != null && site.Seen.Select(r => r.RequestUri!.Segments[^1]).OrderBy(x => x).SequenceEqual(new[] { "flags.json", "lists.json", "manifest.json", "manifest.sig", "params.json" })
            && site.Seen.All(r => r.Method == HttpMethod.Get && r.RequestUri!.Query == "" && !r.Headers.Contains("Cookie") && r.Headers.UserAgent.ToString() == AppIds.UserAgent), string.Join(",", site.Seen.Select(r => r.RequestUri)));
        site.Files["manifest.sig"] = U(Sign(other, Good()));
        site.Seen.Clear();
        string fetchWhy = null;
        try { await DataUpdate.Fetch("https://data.example/v1/", keys, v, now, site); } catch (DataUpdate.Refused ex) { fetchWhy = ex.Message; }
        check("Data: uma assinatura má no site para antes de pedir os ficheiros", fetchWhy?.Contains("doesn't know") == true && site.Seen.Count == 2, fetchWhy);
        site.Files["manifest.sig"] = U(Sign(key, Good()));
        site.Files["params.json"] = [.. pars, .. new byte[1000]];
        fetchWhy = null;
        try { await DataUpdate.Fetch("https://data.example/v1/", keys, v, now, site); } catch (DataUpdate.Refused ex) { fetchWhy = ex.Message; }
        check("Data: um ficheiro maior que o manifesto diz é cortado à leitura", fetchWhy?.Contains("too big") == true, fetchWhy);
        string httpWhy = null;
        try { await DataUpdate.Fetch("http://data.example/v1/", keys, v, now, site); } catch (ArgumentException ex) { httpWhy = ex.Message; }
        check("Data: só https", httpWhy != null, "");
        check("Data: a pasta do site é a do Pages (site/data/v1) e o histórico é um ficheiro do repositório",
            DataUpdate.BaseUrl == "https://sepd0x.github.io/pickroute/data/v1/" && DataUpdate.HistoryUrl.EndsWith("/blob/main/site/data/HISTORY.md", StringComparison.Ordinal)
            && File.Exists(Path.Combine(Repo, "site", "data", "HISTORY.md")) && Read(".github", "workflows", "pages.yml").Contains("cp -r site/. _site/"), "");

        // ---------------------------------------------------------------- The copy kept: anti-rollback, a match, reset, the disk
        var dir = Path.Combine(Path.GetTempPath(), "srt-data-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            DataUpdate.Fetched F(long r, Dictionary<string, byte[]> f = null)
            {
                f ??= files;
                var m = Manifest(r, now.AddDays(-1), now.AddDays(60), f);
                return new(m, Sign(key, m), f);
            }
            var store = new DataStore(dir, keys, v, now);
            check("Data: sem nada guardado, dados de origem", store.Current == null && store.Active(now) == null && store.Floor == 0, "");
            var r5 = store.Offer(F(5), now, inMatch: false);
            check("Data: a revisão 5 aplica-se fora de uma partida, com uma linha para o Log", r5.Outcome == DataStore.Outcome.Applied && store.Current?.Revision == 5
                && r5.Line.Contains("Data revision 5") && r5.Line.Contains("Applied"), r5.Why ?? r5.Line);
            check("Data: a mesma revisão outra vez não faz nada", store.Offer(F(5), now, false).Outcome == DataStore.Outcome.Same, "");
            var r4 = store.Offer(F(4), now, false);
            check("Data: recusa revisão velha (anti-rollback)", r4.Outcome == DataStore.Outcome.Refused && r4.Why.Contains("older than 5"), r4.Why);
            var r5b = store.Offer(F(5, With("params.json", U("{\"server-ask-seconds\":60}"))), now, false);
            check("Data: recusa o mesmo número com outro conteúdo", r5b.Outcome == DataStore.Outcome.Refused && r5b.Why.Contains("other content"), r5b.Why);
            var r6 = store.Offer(F(6), now, inMatch: true);
            check("Data: durante uma partida espera (nada muda na ligação)", r6.Outcome == DataStore.Outcome.Waiting && store.Current.Revision == 5 && store.Pending?.Revision == 6, r6.Line);
            check("Data: ainda na partida, continua à espera", store.ApplyPending(now, inMatch: true) == null && store.Current.Revision == 5, "");
            var a6 = store.ApplyPending(now, inMatch: false);
            check("Data: acabada a partida, aplica-se", a6?.Outcome == DataStore.Outcome.Applied && store.Current.Revision == 6 && store.Pending == null, a6?.Why);
            check("Data: a troca é atómica (escreve ao lado e troca; não fica ficheiro a meio)", File.Exists(Path.Combine(dir, "current.json")) && !Directory.EnumerateFiles(dir, "*.new").Any(), "");

            var again = new DataStore(dir, keys, v, now);
            check("Data: a cópia guardada volta no arranque, verificada outra vez", again.Current?.Revision == 6 && again.Floor == 6 && again.LoadNote == null, again.LoadNote);
            check("Data: expirada no arranque, ficam os dados de origem (e o número mais novo)", new DataStore(dir, keys, v, now.AddDays(61)) is { Current: null, Floor: 6 }, "");
            check("Data: noutra versão fora do min..max, dados de origem", new DataStore(dir, keys, "1.3.0", now).Current == null, "");

            again.Reset();
            check("Data: Reset to built-in data tira a revisão e guarda o número", again.Current == null && again.Floor == 6 && new DataStore(dir, keys, v, now).Current == null, "");
            check("Data: depois do Reset, uma revisão velha continua recusada", again.Offer(F(5), now, false).Outcome == DataStore.Outcome.Refused, "");
            check("Data: depois do Reset, a verificação diária não volta a pôr a mesma revisão", again.Offer(F(6), now, false, byHand: false).Outcome == DataStore.Outcome.Same && again.Current == null, "");
            check("Data: depois do Reset, Check now volta a tomar a mesma revisão", again.Offer(F(6), now, false).Outcome == DataStore.Outcome.Applied, "");
            again.Reset();
            check("Data: o Reset fica guardado no disco (a verificação diária depois de reabrir também não a põe)",
                new DataStore(dir, keys, v, now).Offer(F(6), now, false, byHand: false).Outcome == DataStore.Outcome.Same, "");
            check("Data: depois do Reset, uma revisão nova aplica-se na verificação diária", new DataStore(dir, keys, v, now).Offer(F(7), now, false, byHand: false).Outcome == DataStore.Outcome.Applied, "");
            var huge = new DataStore(null, keys, v, now).Offer(F(DataUpdate.MaxRevision + 1), now, false);
            check("Data: uma revisão acima de 1 000 000 é recusada (não deixa as cópias sem lugar para a seguinte)", huge.Outcome == DataStore.Outcome.Refused && huge.Why.Contains("past"), huge.Why);
            check("Data: a revisão 1 000 000 ainda passa", new DataStore(null, keys, v, now).Offer(F(DataUpdate.MaxRevision), now, false).Outcome == DataStore.Outcome.Applied, "");
            check("Data: uma build de testes com SRT_DATA_KEY ou SRT_DATA_URL não usa a pasta do número mais novo do release",
                Read("src", "Views", "MainWindow.DataUpdates.cs").Contains("DataUpdate.KeysInUse.Count != DataUpdate.PublicKeys.Length || DataUpdate.BaseInUse != DataUpdate.BaseUrl) return null;"), "");
            check("Data: uma marca que também faz teclados e SSDs (Samsung) só conta com nome de telemóvel, mesmo numa revisão",
                PhoneUsb.VendorOf("04E8", false) == null && PhoneUsb.VendorOf("04E8", true) == "Samsung" && PhoneUsb.VendorOf("18D1", false) == "Google", "");

            var saved = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "current.json")))!;
            saved["Files"]!["params.json"] = Convert.ToBase64String(U("{\"server-ask-seconds\":11,\"cs2-max-ping-default\":120,\"flagged-player-ask-seconds\":8}"));
            File.WriteAllText(Path.Combine(dir, "current.json"), saved.ToJsonString());
            var mexida = new DataStore(dir, keys, v, now);
            check("Data: a cópia mexida no disco é posta de parte (dados de origem, diz porquê)", mexida.Current == null && mexida.LoadNote?.Contains("SHA-256") == true, mexida.LoadNote);
            File.WriteAllText(Path.Combine(dir, "current.json"), "{\"Manifest\":\"%%%\"}");
            check("Data: lixo no disco não parte o arranque", new DataStore(dir, keys, v, now).Current == null, "");

            var mem = new DataStore(null, keys, v, now);
            check("Data: sem pasta funciona só em memória", mem.Offer(F(2), now, false).Outcome == DataStore.Outcome.Applied && mem.Current?.Revision == 2, "");
            store.Checked(now, "same");
            check("Data: verifica uma vez por dia (e com o relógio para trás)", !DataStore.Due(now, now.AddHours(23)) && DataStore.Due(now, now.AddHours(24)) && DataStore.Due(null, now)
                && DataStore.Due(now, now.AddHours(-2)) && new DataStore(dir, keys, v, now).LastCheck == now, "");
            check("Data: a cache fica numa pasta só de admins em %ProgramData% (criada com Adb.SafeDir)",
                DataStore.DefaultDir == Path.Combine(AppIds.ProgramDataDir, "data-updates") && Read("src", "Views", "MainWindow.DataUpdates.cs").Contains("Adb.SafeDir(DataStore.DefaultDir)"), "");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        // ---------------------------------------------------------------- The rest of the app reads it
        check("Data: os números de origem são as constantes de antes", MainWindow.AskEvery.TotalSeconds == DataUpdate.Rule(DataParam.ServerAskSeconds).Default
            && MainWindow.WatchEvery(true) == TimeSpan.FromSeconds(5) && MainWindow.WatchEvery(false) == MainWindow.AskEvery
            && DataUpdate.Rule(DataParam.Cs2OpenGiveUpSeconds).Default == MainWindow.Cs2OpenGiveUp && DataUpdate.Rule(DataParam.Cs2MenuWaitSeconds).Default == MainWindow.Cs2MenuWait
            && DataUpdate.Rule(DataParam.IpChangeFirstWaitSeconds).Default == IpChangeRun.FirstWait.TotalSeconds && DataUpdate.Rule(DataParam.Cs2MaxPingDefault).Default == MaxPing.Cs2Default
            && DataUpdate.Params.All(p => p.Default >= p.Min && p.Default <= p.Max), "");
        var pop = new Pop("nbo", "Example Cloud Nairobi City (Kenya)", 36.8, -1.3, []);
        check("Data: sem revisão, um país novo vai pelo mapa e o fornecedor fica no nome", Regions.Describe(pop).City == "Example Cloud Nairobi City", Regions.Describe(pop).City);
        try
        {
            DataNow.Use(rev);
            check("Data: com a revisão, os números mudam onde são usados", MainWindow.WatchEvery(false) == TimeSpan.FromSeconds(45) && MainWindow.WatchEvery(true) == TimeSpan.FromSeconds(8)
                && MaxPing.ReadSaved("", null) == 120 && DataNow.Value(DataParam.BadLossPercent) == Quality.BadLossPct, "");
            check("Data: com a revisão, as listas ganham as entradas (cidade, país, continente, fornecedor)",
                Regions.Describe(pop) == ("Nairobi", (string)null, "Kenya") && Regions.Continent("Kenya", 0, 60) == "Africa" && Regions.Continent("Germany", 0, 0) == "Europe"
                && Regions.KnownCountries.Contains("Kenya"), Regions.Describe(pop).ToString());
            check("Data: com a revisão, um telemóvel de um fabricante novo é reconhecido",
                PhoneUsb.Summarize([new UsbDevice(@"USB\VID_1EBF&PID_0001\X", "Device", null)]).Vendor == "Example Phones", "");
            check("Data: a flag desliga a parte pelo mesmo caminho da configuração do projeto", ProjectSwitches.Off(ProjectSwitch.Automations) is { } off && off.Reason["en"].Contains("Steam")
                && ProjectSwitches.Off(ProjectSwitch.Idle) == null, "");
        }
        finally { DataNow.Use(null); }
        check("Data: sem revisão, tudo volta aos dados de origem", Regions.Continent("Kenya", 36.8, -1.3) != "Kenya" && !Regions.KnownCountries.Contains("Kenya")
            && ProjectSwitches.Off(ProjectSwitch.Automations) == null && MainWindow.WatchEvery(false) == MainWindow.AskEvery, "");

        // ---------------------------------------------------------------- Settings > Updates
        var xaml = Read("src", "MainWindow.xaml");
        var updates = xaml[xaml.IndexOf("Header=\"Updates\"", StringComparison.Ordinal)..xaml.IndexOf("Header=\"Maintenance\"", StringComparison.Ordinal)];
        check("Data: Settings > Updates mostra Application updates e Data updates, com Check now, Reset, histórico e o texto do que nunca faz",
            updates.Contains("Text=\"Application updates\"") && updates.Contains("Text=\"Data updates\"") && updates.Contains("x:Name=\"DataUpdatesBox\"")
            && updates.Contains("Click=\"DataCheckNow_Click\"") && updates.Contains("Content=\"Reset to built-in data\"") && updates.Contains("Click=\"DataHistory_Click\"")
            && updates.Contains("Data updates can't install software, run scripts or change the Pickroute executable."), "");
        check("Data: ligado de origem, e só com Check for updates", new Settings().DataUpdates && Read("src", "Views", "MainWindow.DataUpdates.cs").Contains("_s.CheckUpdates && _s.DataUpdates"), "");
        check("Data: What the app contacts tem a linha dos Data updates (o site, só com os dois ligados)",
            Contacts.All.Single(c => c.What.StartsWith("Data updates", StringComparison.Ordinal)) is { } line && line.Hosts.SequenceEqual(new[] { "sepd0x.github.io" })
            && line.On(new Contacts.State(true, false, false, false, false, false, DataUpdates: true)) && !line.On(new Contacts.State(false, false, false, false, false, false, DataUpdates: true))
            && !line.On(new Contacts.State(true, true, true, true, true, true)), "");
        check("Data: o arranque (--restore, a instância única) nunca os lê: nunca impedem a app de abrir",
            !(Read("src", "Program.cs") + Read("src", "App.xaml.cs")).Contains("DataUpdate"), "");
    }
}
