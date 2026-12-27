#nullable enable
using System.IO;
using System.Net.Http;
using SRT;
using SRT.Core;

// 1.1.2: as correções de segurança da revisão de 4 dez. que cabem na 1.1.x, cada uma com o seu teste (P4, P2, R2, S1, U1, U4, P6, R8, K1).
static class Protecao112Tests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Repo => SecurityTests.Repo();
    static string Src(string rel) => File.ReadAllText(Path.Combine(Repo, "src", rel)).Replace("\r\n", "\n");
    static string Tmp(string name) => Path.Combine(Path.GetTempPath(), $"pickroute-protecao-{Environment.ProcessId}-{name}");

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

    public static void Run(CheckFn check)
    {
        P4(check);
        P2(check);
        R2(check);
        S1(check);
        U4(check);
        P6(check);
        R8(check);
        U1(check);
        K1(check);
        A7(check);
        S5(check);
    }

    /// <summary>Grava o que o Guard pede ao broker; nunca mexe na Firewall nem nas rotas deste PC.</summary>
    sealed class Gravador : INetworkBroker
    {
        public readonly List<string> Calls = new();
        public void ApplyRule(Firewall.FwRule rule) { lock (Calls) Calls.Add("apply " + rule.Name); }
        public void RemoveRule(string name) { lock (Calls) Calls.Add("remove " + name); }
        public int BlockEverySource(string name) { lock (Calls) Calls.Add("block-all " + name); return 1; }
        public void RemoveBannedIpExcept(IEnumerable<string> keep) { lock (Calls) Calls.Add("banned-except"); }
        public (int Removed, int Left) RemoveLegacyRules() { lock (Calls) Calls.Add("legacy"); return (0, 0); }
        public Task<ProcResult> AddRoute(string prefix, Adapter via, int metric = 1) { lock (Calls) Calls.Add("add " + prefix); return Task.FromResult(new ProcResult(0, "")); }
        public Task<ProcResult> DeleteRoute(Net.Route route) { lock (Calls) Calls.Add("delete " + route.Prefix); return Task.FromResult(new ProcResult(0, "")); }
        public Task<ProcResult> KeepPcOffAdapter(int index, bool on) { lock (Calls) Calls.Add($"metric {index} {on}"); return Task.FromResult(new ProcResult(0, "")); }
        public Task<ProcResult> ResetPhoneAdapters(IReadOnlyCollection<int> indexes) { lock (Calls) Calls.Add("reset"); return Task.FromResult(new ProcResult(0, "")); }
    }

    // S5: a PRIVACY-AND-SECURITY.md não falava do relatório de falha (o que leva, que se vê todo, que só sai com Send, quanto tempo fica).
    static void S5(CheckFn check)
    {
        var doc = File.ReadAllText(Path.Combine(Repo, "docs", "PRIVACY-AND-SECURITY.md")).Replace("\r\n", "\n");
        var i = doc.IndexOf("\n## Crash reports\n", StringComparison.Ordinal);
        var part = i < 0 ? "" : doc[i..doc.IndexOf("\n## ", i + 5, StringComparison.Ordinal)];
        check("S5: a PRIVACY tem uma secção do relatório de falha", part.Length > 0);
        check("S5: diz o que leva e o que nunca leva", part.Contains("**What it holds:**") && part.Contains("**What it never holds:**") && part.Contains("TELEMETRY.md#crash-report"));
        check("S5: diz que se vê tudo e que só sai com Send", part.Contains("the whole report under them") && part.Contains("**Only with Send:**") && part.Contains("Don't send sends nothing"));
        check("S5: diz quanto tempo fica (90 dias, como o Worker) e as tentativas da app",
            part.Contains("deletes each one after 90 days") && part.Contains($"up to {CrashReport.MaxTries} times within {CrashReport.MaxAge.TotalDays} days")
            && File.ReadAllText(Path.Combine(Repo, "worker", "stats", "src", "crash.js")).Contains("CRASH_KEEP_DAYS = 90"));
        check("S5: o relatório está na lista do que sai do PC e do que fica nele", doc.Contains("| A crash report, since 1.2.0:") && doc.Contains("(`crash-send.json`)"));
    }

    // A7: com Send, a app apagava o relatório antes de o enviar e não voltava a tentar: um servidor em baixo (ou cheio) perdia-o.
    static void A7(CheckFn check)
    {
        var file = Tmp("crash-send.json");
        var now = new DateTime(2026, 12, 4, 20, 0, 0);
        var sends = new List<string>();
        Func<string, Task<bool>> fails = b => { sends.Add(b); return Task.FromResult(false); };
        Func<string, Task<bool>> works = b => { sends.Add(b); return Task.FromResult(true); };
        bool? Send(Func<string, Task<bool>> s, DateTime at) => CrashReport.SendQueued(s, at, file).GetAwaiter().GetResult();
        try
        {
            check("A7: o Send guarda o relatório antes de o mandar", CrashReport.Queue("{\"v\":1}", now, file) && File.Exists(file));
            check("A7: o envio falhou: fica para o próximo arranque", Send(fails, now) == false && File.Exists(file) && CrashReport.LoadOutgoing(file)!.Tries == 1);
            check("A7: no arranque seguinte vai outra vez, o mesmo texto", Send(works, now.AddHours(1)) == true && !File.Exists(file) && sends.Count == 2 && sends.All(b => b == "{\"v\":1}"));
            check("A7: nada guardado: nada a enviar", Send(works, now) == null && sends.Count == 2);

            CrashReport.Queue("x", now, file);
            sends.Clear();
            for (var i = 0; i < 5; i++) Send(fails, now.AddHours(i));
            check("A7: no máximo 3 tentativas, e depois sai do disco", sends.Count == CrashReport.MaxTries && !File.Exists(file), sends.Count.ToString());

            CrashReport.Queue("x", now, file);
            sends.Clear();
            check("A7: passados 7 dias já não vai e sai do disco", Send(works, now.AddDays(8)) == false && sends.Count == 0 && !File.Exists(file));
            CrashReport.Queue("x", now, file);
            check("A7: um que rebenta ao enviar conta como falhado", Send(_ => throw new InvalidOperationException(), now) == false && File.Exists(file));

            // Um relatório novo (Send) enquanto o anterior ainda vai a caminho: a chegada do anterior não apaga o novo
            File.Delete(file);
            CrashReport.Queue("antigo", now, file);
            Func<string, Task<bool>> novoPeloMeio = b => { sends.Add(b); CrashReport.Queue("novo", now.AddMinutes(1), file); return Task.FromResult(true); };
            sends.Clear();
            check("Fila de crash: o anterior chega e o novo, guardado entretanto, fica para o seu envio",
                Send(novoPeloMeio, now) == true && CrashReport.LoadOutgoing(file) is { Body: "novo", Tries: 0 } && sends.SequenceEqual(new[] { "antigo" }));
            check("Fila de crash: o novo vai depois e só então sai do disco", Send(works, now.AddMinutes(2)) == true && !File.Exists(file) && sends.Last() == "novo");
            // O mesmo quando o anterior desiste (sem tentativas): o novo não se perde
            CrashReport.Queue("antigo", now, file);
            var o = CrashReport.LoadOutgoing(file)!;
            o.Tries = CrashReport.MaxTries - 1;
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(o));
            Func<string, Task<bool>> falhaComNovo = b => { CrashReport.Queue("novo", now.AddMinutes(1), file); return Task.FromResult(false); };
            check("Fila de crash: o anterior sem tentativas sai sem levar o novo", Send(falhaComNovo, now) == false && CrashReport.LoadOutgoing(file)?.Body == "novo");
        }
        finally { try { File.Delete(file); } catch { } }

        var ask = Src("Views/MainWindow.CrashReport.cs");
        var body = Body(ask, "async void AskCrashReport(");
        check("A7: com Send guarda primeiro e envia pelo SendQueued (sem guardar, envia uma vez como antes)",
            body.Contains("var sent = CrashReport.Queue(body, DateTime.Now)") && body.Contains("await CrashReport.SendQueued(Telemetry.SendCrash, DateTime.Now) == true")
            && body.IndexOf("if (!send)", StringComparison.Ordinal) < body.IndexOf("CrashReport.Queue(", StringComparison.Ordinal));
        check("A7: o arranque tenta outra vez o que ficou, sem pergunta", Body(ask, "void CrashReportHook()").Contains("SendKeptCrashReport();")
            && Body(ask, "static void SendKeptCrashReport()").Contains("CrashReport.SendQueued(Telemetry.SendCrash, DateTime.Now)"));
        check("A7: Don't send não guarda nada para enviar", body.Contains("if (!send) { Log.Info(\"Crash report not sent (Don't send). It stays in crash.txt on this PC.\"); return; }"));
    }

    // K1: a limpeza do relatório de crash deixava passar o nome da empresa no OneDrive, perfis fora de \Users, o servidor de uma partilha,
    // o nome da máquina com o domínio, o SID do Windows e uma password num URL. A pessoa vê o texto todo antes de mandar, mas não devia lá estar.
    const string FakePass = "Exemplo" + "123";

    static void K1(CheckFn check)
    {
        (string Name, string Text, string Gone)[] bad =
        [
            ("OneDrive da empresa", @"Could not find a part of the path 'C:\Users\Exemplo\OneDrive - Exemplo Construcoes Lda\Desktop\bug.txt'", "Exemplo Construcoes"),
            ("perfil num caminho file:///", "file:///C:/Users/" + "Nome%20Exemplo/Desktop/cfg.json", "Nome%20Exemplo"),   // por partes: um nome com espaço não é um dos de exemplo do RepoPublicoTests
            ("servidor de uma partilha (UNC)", @"Access to the path '\\NAS-FAMILIA-EXEMPLO\partilha\pickroute.json' is denied.", "FAMILIA-EXEMPLO"),
            ("máquina com o domínio", "Host desktop-ab12.exemplo-lda.local not found", "exemplo-lda"),
            ("servidor da rede de casa (.lan)", "No such host is known. (nas.exemplo.lan:443)", "exemplo"),
            ("SID do Windows", @"HKEY_USERS\S-1-5-21-1111111111-2222222222-3333333333-1001\Software", "1111111111"),
            ("utilizador e password num URL", "GET http://" + "admin:" + FakePass + "@router:8080/ failed", FakePass),   // montado aqui: não é uma password a sério
        ];
        foreach (var (name, text, gone) in bad)
        {
            var clean = CrashReport.Clean(text);
            check("K1: o relatório de crash tapa " + name, !clean.Contains(gone, StringComparison.OrdinalIgnoreCase) && clean.Contains(Rec.Mask), clean);
        }
        (string Name, string Text)[] keep =
        [
            ("um caminho longo do Windows", @"\\?\C:\Program Files\Pickroute\x.dll"),
            ("um pipe", @"\\.\pipe\pickroute"),
            ("uma pilha de .NET", "   at SRT.Core.Network.Guard.KeepOnClose(Boolean cs2Running) in Guard.cs:line 742"),
            ("o OneDrive pessoal", @"%USERPROFILE%\OneDrive\Desktop\x"),
            ("um URL sem utilizador", "GET https://api.github.com/repos/example/example/releases failed: 403"),
            ("a pasta Local da AppData", @"%USERPROFILE%\AppData\Local\Temp\x.tmp"),
        ];
        foreach (var (name, text) in keep)
            check("K1: e deixa como está " + name, CrashReport.Clean(text) == text, CrashReport.Clean(text));
        var src = Body(Src("Core/CrashReport.cs"), "public static string Clean(");
        check("K1: a pasta do perfil e o domínio da rede também contam como palavras pessoais", src.Contains("ProfileFolderName(), DnsDomain()") && src.Contains("text = Extra.Replace(text, Rec.Mask);"));
    }

    // U1: o release-key.mjs só conferia a atestação pelo workflow e pelo nome da tag. Com escrita no repo (sem a chave), mover a tag para
    // outro commit com o release.yml mudado dava um exe que passava e que acabava assinado.
    static void U1(CheckFn check)
    {
        var path = Path.Combine(Repo, "tools", "release-key.mjs");
        var key = File.ReadAllText(path).Replace("\r\n", "\n");
        var sign = key[key.IndexOf("async function sign()", StringComparison.Ordinal)..];
        check("U1: o commit é o da tag neste clone, e tem de estar no main ou num ramo release/",
            key.Contains("git(['rev-parse', '--verify', '--quiet', `refs/tags/${tag}^{commit}`])")
            && key.Contains("git(['for-each-ref', '--format=%(refname:short)', '--contains', c.out, 'refs/heads/main', 'refs/heads/release'])")
            && sign.Contains("const { commit, branches } = localCommit(tag);"));
        check("U1: a atestação tem de ser desse commit (fonte e workflow)", sign.Contains("'--source-digest', commit, '--signer-digest', commit"));
        var shown = sign.IndexOf("console.log(`About to sign ${tag}: commit ${commit}", StringComparison.Ordinal);
        check("U1: o commit e o SHA-256 aparecem antes da frase-passe", shown > 0 && shown < sign.IndexOf("ask('Passphrase: ', true)", StringComparison.Ordinal)
            && key.Contains("gh(['release', 'download', tag,")
            && sign.IndexOf("localCommit(tag)", StringComparison.Ordinal) is >= 0 and var lc && lc < sign.IndexOf("downloadRelease(tag)", StringComparison.Ordinal));
        var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("node", $"--check \"{path}\"") { UseShellExecute = false, RedirectStandardError = true })!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit(20000);
        check("U1: o release-key.mjs continua a ser JavaScript válido", p.ExitCode == 0, err.Trim());
        check("U1: o RELEASING diz como impedir que as tags v* mudem no GitHub", File.ReadAllText(Path.Combine(Repo, "docs", "RELEASING.md")).Contains("Restrict deletions"));
    }

    // R8: o tools\restore.cmd não conhecia o "UsbNcm Host Device" que a app trata como telemóvel: num telemóvel NCM com Save mobile data
    // aplicado, o script não devolvia a rota por defeito e o PC ficava sem internet pelo telemóvel até reiniciar.
    static void R8(CheckFn check)
    {
        var adapters = Src("Core/Network/Adapters.cs");
        var m = System.Text.RegularExpressions.Regex.Match(adapters, @"PhonePattern = new\(\s*""([^""]+)""");
        var cmd = File.ReadAllLines(Path.Combine(Repo, "tools", "restore.cmd")).FirstOrDefault(l => l.Contains("IgnoreDefaultRoutes")) ?? "";
        var terms = m.Success ? m.Groups[1].Value.Split('|') : [];
        var missing = terms.Where(t => !cmd.Contains(t, StringComparison.Ordinal)).ToList();
        check("R8: o restore.cmd conhece os mesmos telemóveis que a app (UsbNcm incluído)", terms.Length > 5 && terms.Contains("UsbNcm") && missing.Count == 0, string.Join(", ", missing));
        check("R8: com a mesma expressão, por inteiro", m.Success && cmd.Contains("-match '" + m.Groups[1].Value + "'"));
    }

    // P6: o --restore não corre o FolderProblem; com o SRT_Dados movido (não copiado) para Program Files, outros programas podiam mudá-lo
    // e a app admin escrevia lá o registo.
    static void P6(CheckFn check)
    {
        var asked = 0;
        bool Unsafe() { asked++; return true; }
        check("P6: --restore como admin com um SRT_Dados que outros mudam não escreve nada", SRT.Program.RestoreDataUnsafe(true, true, true, Unsafe));
        check("P6: com o SRT_Dados só de admins escreve como antes", !SRT.Program.RestoreDataUnsafe(true, true, true, () => false));
        asked = 0;
        check("P6: sem --restore, sem admin ou sem SRT_Dados nem se pergunta (o FolderProblem trata do arranque normal)",
            !SRT.Program.RestoreDataUnsafe(true, false, true, Unsafe) && !SRT.Program.RestoreDataUnsafe(false, true, true, Unsafe) && !SRT.Program.RestoreDataUnsafe(true, true, false, Unsafe) && asked == 0);
        var main = Src("Program.cs");
        var block = main[main.IndexOf("#if !DEBUG", StringComparison.Ordinal)..];
        block = block[..block.IndexOf("#endif", StringComparison.Ordinal)];
        check("P6: o arranque usa-o (com o link também) e põe o ReadOnly", block.Contains("dataUnsafe = RestoreDataUnsafe(Adb.Elevated, AppIds.Args.IsRestore(args), Directory.Exists(Paths.Data),")
            && block.Contains("Paths.IsLink(Paths.Data) || Adb.UsersCanWrite(Paths.Data)") && main.Contains("if (folderWhy != null || staged || appDirUnsafe || dataUnsafe) Paths.ReadOnly = true;"));
    }

    /// <summary>Um corpo sem fim (e sem Content-Length): só pára quem o lê.</summary>
    sealed class Endless : Stream
    {
        public long Served;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => Served; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) { Array.Fill(buffer, (byte)'a', offset, count); Served += count; return count; }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    sealed class Serve(Func<HttpContent> body) : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = body() });
    }

    // U4: o .sha256 e o .sig da release eram lidos inteiros para a memória (até 2 GB) antes de a assinatura ser vista.
    static void U4(CheckFn check)
    {
        const string url = "https://github.com/example/example/releases/download/v1.1.2/Pickroute.exe.sha256";
        var endless = new Endless();
        string? why = null;
        try { using var http = new System.Net.Http.HttpClient(new Serve(() => new StreamContent(endless))); Updater.GetSmall(http, url).GetAwaiter().GetResult(); }
        catch (InvalidDataException ex) { why = ex.Message; }
        check("U4: um .sha256 sem fim é recusado sem ser lido inteiro", why != null && endless.Served < 1_000_000, $"{endless.Served} bytes lidos");
        why = null;
        try { using var http = new System.Net.Http.HttpClient(new Serve(() => new ByteArrayContent(new byte[Updater.SmallLimit + 1]))); Updater.GetSmall(http, url).GetAwaiter().GetResult(); }
        catch (InvalidDataException ex) { why = ex.Message; }
        check("U4: um .sig maior que 4 KB é recusado", why != null);
        var line = System.Text.Encoding.UTF8.GetBytes(new string('a', 64) + "  Pickroute.exe\n");
        using (var http = new System.Net.Http.HttpClient(new Serve(() => new ByteArrayContent(line))))
            check("U4: um .sha256 normal lê-se como antes", Updater.GetSmall(http, url).GetAwaiter().GetResult().AsSpan().SequenceEqual(line));
        var dl = Body(Src("Core/Updater.cs"), "public static async Task<string> Download(") + Body(Src("Core/Updater.cs"), "static async Task<string> SignedHash(");
        check("U4: o Update lê os dois pelo GetSmall", dl.Contains("() => GetSmall(http, r.ShaUrl, ct)") && dl.Contains("() => GetSmall(http, r.SigUrl, ct)")
            && !dl.Contains("GetByteArrayAsync") && !dl.Contains("GetStringAsync"));
    }

    // S1: o Install copiava profiles\sessions para Program Files com a ACL herdada (Users lê). Os .bin são DPAPI do utilizador com
    // entropia pública: qualquer programa dele, sem admin, abria-os. Ficava assim até alguém abrir a página Profiles.
    static void S1(CheckFn check)
    {
        check("S1: a pasta das sessões e as sessions.old- são reconhecidas, o resto não",
            SessionStore.IsSessionsDir(@"profiles\sessions") && SessionStore.IsSessionsDir(@"Profiles\Sessions\") && SessionStore.IsSessionsDir(@"profiles\sessions.old-20261201-101010")
            && !SessionStore.IsSessionsDir("profiles") && !SessionStore.IsSessionsDir(@"profiles\snapshots") && !SessionStore.IsSessionsDir("sessions") && !SessionStore.IsSessionsDir(@"x\profiles\sessions"));
        var src = Tmp("s1-de");
        var dst = Tmp("s1-para");
        try
        {
            Directory.CreateDirectory(Path.Combine(src, "profiles", "sessions"));
            Directory.CreateDirectory(Path.Combine(src, "profiles", "snapshots"));
            File.WriteAllText(Path.Combine(src, "profiles", "sessions", "76561198000000001.bin"), "x");
            File.WriteAllText(Path.Combine(src, "profiles", "snapshots", "a.json"), "{}");
            var (files, _) = Installer.CopyData(src, dst);
            var sessions = Path.Combine(dst, "profiles", "sessions");
            var bin = Path.Combine(sessions, "76561198000000001.bin");
            check("S1: o Install copia as sessões (ninguém tem de voltar a entrar)", files == 2 && File.Exists(bin), files.ToString());
            check("S1: a pasta copiada fica trancada (só admins e SYSTEM, ou só o utilizador sem admin)", SessionStore.Locked(sessions));
            var open = new System.Security.Principal.SecurityIdentifier[]
            {
                new(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, null), new(System.Security.Principal.WellKnownSidType.AuthenticatedUserSid, null),
                new(System.Security.Principal.WellKnownSidType.WorldSid, null),
            };
            var rules = new FileInfo(bin).GetAccessControl().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier))
                .Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
            check("S1: o .bin copiado não deixa ler Users, Authenticated Users nem Everyone",
                rules.Count > 0 && !rules.Any(r => r.AccessControlType == System.Security.AccessControl.AccessControlType.Allow && open.Contains((System.Security.Principal.SecurityIdentifier)r.IdentityReference)),
                rules.Count + " regra(s)");
            check("S1: o resto da pasta copia-se como antes (não trancado)", !SessionStore.Locked(Path.Combine(dst, "profiles", "snapshots")));
        }
        finally { try { Directory.Delete(src, true); } catch { } try { Directory.Delete(dst, true); } catch { } }

        // A rede de segurança: uma pasta das sessões que não está trancada tranca-se no arranque, não só ao abrir Profiles
        var loose = Tmp("s1-solta");
        try
        {
            Directory.CreateDirectory(loose);
            File.WriteAllText(Path.Combine(loose, "76561198000000002.bin"), "não abre");
            check("S1: a pasta solta não está trancada", !SessionStore.Locked(loose));
            SessionStore.SecureAtStart(loose);
            check("S1: o SecureAtStart tranca-a (e o que não abre não passa)", SessionStore.Locked(loose) && !File.Exists(Path.Combine(loose, "76561198000000002.bin")));
        }
        finally
        {
            try { Directory.Delete(loose, true); } catch { }
            foreach (var d in Directory.GetDirectories(Path.GetDirectoryName(loose)!, Path.GetFileName(loose) + ".old-*")) try { Directory.Delete(d, true); } catch { }
        }
        var app = Src("App.xaml.cs");
        check("S1: o arranque chama-o fora da janela, uma vez", app.Contains("try { SessionStore.SecureAtStart(); } catch (Exception ex)")
            && app.IndexOf("SessionStore.SecureAtStart()", StringComparison.Ordinal) > app.IndexOf("Task.Run(() =>", StringComparison.Ordinal));
        check("S1: o CopyData faz a pasta das sessões trancada", Body(Src("Core/Installer.cs"), "public static (int Files, int Skipped) CopyData(").Contains("if (SessionStore.IsSessionsDir(rel)) SessionStore.CreateLocked(Path.Combine(to, rel));"));
    }

    // R2: fechar com Keep, um crash ou a app morta deixavam o kill switch e a trava do CS2 a deixar passar o IP local do telemóvel sem
    // ninguém a medir o IP. Um Android entra sozinho no Wi-Fi de casa sem mudar esse IP local, e os servidores viam o IP de casa.
    static void R2(CheckFn check)
    {
        // As travas do Dota 2 e do Deadlock fecham com a do CS2 (1.2.3)
        var locks = new[] { Firewall.RuleName, Firewall.Cs2RuleName }.Concat(Firewall.GameLockNames).ToArray();
        check("R2: Keep com o CS2 fechado fecha o kill switch e a trava do CS2 a todas as ligações",
            Guard.ClosedRules(cs2Running: false).ToHashSet().SetEquals(locks));
        // Cada trava segue o seu jogo: com o CS2 aberto e o Dota 2 e o Deadlock fechados, só as destes fecham
        check("R2: Keep com o CS2 aberto deixa-os (o jogo não é cortado; a app avisa antes)",
            Guard.ClosedRules(cs2Running: true).ToHashSet().SetEquals(Firewall.GameLockNames) && Guard.ClosedRules(true, gamesOpen: [RegionGames.Dota2, RegionGames.Deadlock]).Length == 0);
        check("R2: um crash fecha-os sempre, com ou sem CS2", Guard.ClosedRules(true, crash: true).ToHashSet().SetEquals(locks) && Guard.ClosedRules(false, crash: true).ToHashSet().SetEquals(locks));

        var closed = new List<string>();
        var removed = new List<string>();
        var ok = Guard.RemoveOnCrash(TimeSpan.FromSeconds(2), n => { lock (removed) removed.Add(n); }, n => { lock (closed) { closed.Add(n); removed.Add("close:" + n); } });
        check("R2: no crash o kill switch e a trava ficam sem IP permitido, antes de tirar as regras do Whole PC",
            ok && closed.ToHashSet().SetEquals(locks) && removed.Take(locks.Length).All(n => n.StartsWith("close:")) && removed.Count == locks.Length + 3, string.Join(", ", removed));

        var guard = Src("Core/Network/Guard.cs");
        var keep = Body(guard, "public Task KeepOnClose(bool cs2Running,");
        check("R2: o KeepOnClose fecha-os primeiro, pelo broker (BlockEverySource)", keep.Contains("foreach (var n in ClosedRules(cs2Running, gamesOpen: gamesOpen)) _net.BlockEverySource(n);")
            && keep.IndexOf("BlockEverySource", StringComparison.Ordinal) < keep.IndexOf("_fw.Remaining()", StringComparison.Ordinal) && !keep.Contains("Firewall.BlockEverySource"));
        var crash = Body(guard, "public static bool RemoveOnCrash(");
        check("R2: o crash fecha-os e tira as do Whole PC pelo broker", crash.Contains("remove ??= NetworkBroker.Current.RemoveRule;")
            && crash.Contains("close ??= n => NetworkBroker.Current.BlockEverySource(n);") && !crash.Contains("Firewall.BlockEverySource") && !crash.Contains("Firewall.Remove"));
        check("R2: o broker direto fecha-as na Firewall (BlockEverySource)", Src("Core/Network/NetworkBroker.cs").Contains("public int BlockEverySource(string name) => Firewall.BlockEverySource(name);"));

        // O RemoveOnCrash sem nada passado usa o broker atual: um gravador, nunca a Firewall deste PC
        var was = NetworkBroker.Current;
        var rec = new Gravador();
        try
        {
            NetworkBroker.Current = rec;
            var done = Guard.RemoveOnCrash(TimeSpan.FromSeconds(2));
            var calls = rec.Calls.ToList();
            check("R2: no crash, pelo broker: o kill switch e a trava a todas as ligações, depois as 3 do Whole PC",
                done && calls.Take(locks.Length).ToHashSet().SetEquals(locks.Select(n => "block-all " + n))
                && calls.Skip(locks.Length).ToHashSet().SetEquals(Firewall.WholePcRules.Select(n => "remove " + n)) && calls.Count == locks.Length + 3, string.Join(", ", calls));
        }
        finally { NetworkBroker.Current = was; }
        var fw = Body(Src("Core/Network/Firewall.cs"), "public static int BlockEverySource(string name)");
        check("R2: fechar é mudar a origem para '*' no sítio (nunca bloqueia menos pelo meio, nunca cria uma regra)",
            fw.Contains("SetP(r, \"LocalAddresses\", \"*\")") && !fw.Contains("Call(rules, \"Add\"") && !fw.Contains("RemoveAllNamed") && fw.Contains("BaseName(Current("));

        // A sério, sem admin: um objeto de regra da Firewall (fora da política) aceita passar de "todas menos o telemóvel" para "*"
        try
        {
            var rule = Activator.CreateInstance(Type.GetTypeFromCLSID(Firewall.RuleClsid, true)!)!;
            void Set(string p, object v) => rule.GetType().InvokeMember(p, System.Reflection.BindingFlags.SetProperty, null, rule, new[] { v });
            Set("LocalAddresses", Firewall.AllExcept("192.0.2.5"));
            var before = (string)rule.GetType().InvokeMember("LocalAddresses", System.Reflection.BindingFlags.GetProperty, null, rule, null)!;
            Set("LocalAddresses", "*");
            var after = (string)rule.GetType().InvokeMember("LocalAddresses", System.Reflection.BindingFlags.GetProperty, null, rule, null)!;
            check("R2: a origem '*' é aceite pela Firewall e lê-se de volta", before != "*" && after == "*", before + " -> " + after);
        }
        catch (Exception ex) { check("R2: a origem '*' é aceite pela Firewall e lê-se de volta", false, ex.Message); }

        var win = Src("Views/MainWindow.Window.cs");
        var closing = Body(win, "async void OnClosing(");
        var branch = closing[closing.IndexOf("if (!_s.CleanupOnExit && _protOn)", StringComparison.Ordinal)..];
        check("R2: fechar com Keep e o CS2 aberto avisa antes de fechar (e Cancel deixa a app aberta)",
            // 1.2.3: a pergunta passa a nomear também o Dota 2 e o Deadlock abertos (OpenGameNames); só com o CS2 o texto é o mesmo
            branch.IndexOf("go = await Ask(ForGames(Loc.T(\"CS2 is still open\"), open), KeepWarning(open), Loc.T(\"Close anyway\"));", StringComparison.Ordinal) is > 0 and var a
            && a < branch.IndexOf("await KeepAndClose();", StringComparison.Ordinal) && branch.Contains("if (!go) { StayOpen(); return; }")   // 1.2.6: o StayOpen faz o _quitting = false e deixa seguir o download
            && branch.Contains("var open = OpenGameNames(Steam.Cs2Running, OtherGamesOnPhone());") && branch.Contains("if (open.Count > 0 && !_cs2KeepWarned && !_sessionEnding")
            && MainWindow.KeepWarning(MainWindow.OpenGameNames(true, null)) == MainWindow.Cs2KeepWarning);
        check("R2: a primeira pergunta do fecho já leva o aviso com o CS2 aberto (e não pergunta duas vezes)",
            MainWindow.CloseKeepText("Your servers", false, cs2Open: true).Contains(MainWindow.Cs2KeepWarning) && !MainWindow.CloseKeepText("Your servers", false).Contains(MainWindow.Cs2KeepWarning)
            && closing.Contains("_cs2KeepWarned = cs2Open || others.Count > 0;"));
        check("R2: 'Keep protection and close' com o CS2 aberto também o diz", closing.Contains("+ \"\\n\\n\" + KeepWarning(inMatch), Loc.T(\"Keep protection and close\")"));
        var text = MainWindow.CloseKeepText("Your servers", true);
        check("R2: a pergunta do fecho já não promete 'só fora do telemóvel'", !text.Contains("outside the phone") && text.Contains("through the phone too") && text.Contains("nothing watches the phone's connection"), text);

        var faq = File.ReadAllText(Path.Combine(Repo, "docs", "FAQ.md"));
        var readme = File.ReadAllText(Path.Combine(Repo, "README.md"));
        var setup = File.ReadAllText(Path.Combine(Repo, "docs", "SETUP.md"));
        check("R2: a FAQ, o README e o SETUP já não prometem que fechar a app não deixa fugir o IP",
            !faq.Contains("closing the app can't leak your IP") && !readme.Contains("can't leak while it's closed") && !setup.Contains("can't leak while it's closed")
            && faq.Contains("nothing watches the phone's connection") && faq.Contains("close the app after the match") && faq.Contains("ended in Task Manager"));
    }

    // P2: o passo do Remove depois de a app fechar corria PowerShell como admin com Wait-Process, Start-Sleep, Get-ItemProperty e
    // Set-ItemProperty. O PowerShell carrega o módulo desses comandos do PSModulePath, que começa nos Documentos do utilizador.
    static void P2(CheckFn check)
    {
        var l = new Uninstall.Leftovers();
        l.Files.Add(@"C:\Program Files\Pickroute\Pickroute.exe");
        l.Dirs.Add(@"C:\Program Files\Pickroute");
        var s = Uninstall.Script(1234, l) ?? "";
        var cmdlets = System.Text.RegularExpressions.Regex.Matches(s, @"\b[A-Za-z]+-[A-Z][A-Za-z]+\b").Select(m => m.Value).ToList();
        check("P2: o passo depois de fechar só usa .NET (nenhum comando Verbo-Nome)", s.Length > 0 && cmdlets.Count == 0, string.Join(", ", cmdlets));
        check("P2: espera pela app, dorme e escreve no registo pelo .NET", s.Contains("[Diagnostics.Process]::GetProcessById(1234).WaitForExit(600000)")
            && s.Contains("[Threading.Thread]::Sleep(500)") && s.Contains("[Microsoft.Win32.Registry]::LocalMachine.OpenSubKey(") && s.Contains("RegistryValueKind]::MultiString"));

        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"));
        psi.Environment["PSModulePath"] = @"C:\Users\Public\Documents\WindowsPowerShell\Modules";
        psi.Environment["PSExecutionPolicyPreference"] = "Bypass";
        Proc.SafePowerShell(psi);
        check("P2: o PowerShell admin só vê os módulos do Windows", psi.Environment["PSModulePath"] == Proc.WindowsModules && !psi.Environment.ContainsKey("PSExecutionPolicyPreference"));
        check("P2: o Proc.Run aplica-o a todo o PowerShell (Guard incluído)", Body(Src("Core/Util.cs"), "public static async Task<ProcResult> Run(").Contains("if (IsPowerShell(psi.FileName)) SafePowerShell(psi);")
            && Proc.IsPowerShell(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "POWERSHELL.EXE")) && !Proc.IsPowerShell(@"C:\x\netsh.exe"));
        check("P2: e o passo do Remove também", Body(Src("Core/Uninstall.cs"), "public static bool AfterExit(").Contains("Proc.SafePowerShell(psi);"));
        check("P2: o broker de rede corre o PowerShell pelo Proc.Run (Save mobile data e o restauro da placa)",
            Src("Core/Network/NetworkBroker.cs").Contains("_powershell = powershell ?? ((args, ms) => Proc.Run(\"powershell\", args, ms));"));
        // Nenhum outro sítio arranca o powershell.exe por fora do Proc.Run sem o SafePowerShell. O Commands.cs só escreve a linha da
        // Jump List: quem a arranca é o Explorer, como tu e sem admin (a app nunca corre esse PowerShell; ComandosTests confere)
        var srcDir = Path.Combine(Repo, "src");
        var sep = Path.DirectorySeparatorChar;
        var direct = Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(sep + "Privado" + sep) && !f.Contains(sep + "obj" + sep) && !f.Contains(sep + "bin" + sep))
            .Select(f => (f, t: File.ReadAllText(f)))
            .Where(x => x.t.Contains("\"powershell.exe\"", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(x.f) is not ("Util.cs" or "Commands.cs") && !x.t.Contains("Proc.SafePowerShell(", StringComparison.Ordinal))
            .Select(x => Path.GetFileName(x.f)).ToList();
        check("P2: nenhum PowerShell arrancado à mão fica sem o SafePowerShell", direct.Count == 0, string.Join(", ", direct));

        // A sério: um PowerShell arrancado assim não tem a pasta dos módulos do utilizador no caminho
        var mods = Tmp("modulos");
        Directory.CreateDirectory(mods);
        try
        {
            var run = new System.Diagnostics.ProcessStartInfo(psi.FileName) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, WorkingDirectory = Environment.SystemDirectory };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", "$env:PSModulePath" }) run.ArgumentList.Add(a);
            run.Environment["PSModulePath"] = mods;
            Proc.SafePowerShell(run);
            using var p = System.Diagnostics.Process.Start(run)!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(30000);
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            check("P2: no PowerShell a sério, nem a pasta de fora nem os Documentos", output.Contains(Proc.WindowsModules, StringComparison.OrdinalIgnoreCase)
                && !output.Contains(mods, StringComparison.OrdinalIgnoreCase) && (docs.Length == 0 || !output.Contains(docs, StringComparison.OrdinalIgnoreCase)), output.Trim());
        }
        finally { try { Directory.Delete(mods, true); } catch { } }
    }

    // P4: o adb (e o servidor que fica a correr) corria como admin com as variáveis do utilizador (HKCU\Environment, que qualquer programa
    // dele muda): ANDROID_ADB_LOG_PATH ou um TEMP numa junção punham o servidor admin a escrever onde esse programa quisesse.
    static void P4(CheckFn check)
    {
        var adbDir = Path.Combine(AppIds.ProgramDataDir, "adb");
        var adb = Path.Combine(adbDir, "adb.exe");
        var psi = new System.Diagnostics.ProcessStartInfo(adb, "devices");
        psi.Environment["ANDROID_ADB_LOG_PATH"] = @"C:\Users\Public\x.log";
        psi.Environment["android_user_home"] = @"C:\Users\Public";
        psi.Environment["ANDROID_ADB_SERVER_PORT"] = "5038";
        psi.Environment["ADB_TRACE"] = "all";
        psi.Environment["ADB_VENDOR_KEYS"] = @"C:\Users\Public\k";
        psi.Environment["TEMP"] = @"C:\Users\Public\t";
        psi.Environment["TMP"] = @"C:\Users\Public\t";
        var tmp = Path.Combine(adbDir, "tmp");
        Adb.StartIn(psi, adb, tmp);
        var left = psi.Environment.Keys.Where(Adb.OwnVariable).ToList();
        check("P4: o adb não recebe nenhuma ANDROID_ nem ADB_ (maiúsculas ou não)", left.Count == 0, string.Join(", ", left));
        check("P4: o TEMP e o TMP do adb são a pasta só de admins", psi.Environment["TEMP"] == tmp && psi.Environment["TMP"] == tmp, psi.Environment["TEMP"] ?? "null");
        check("P4: o resto fica (pasta e PATH do A1)", psi.WorkingDirectory == adbDir && psi.Environment["PATH"] == Environment.SystemDirectory);
        check("P4: ANDROID_ e ADB_ só esses (o resto do ambiente passa)", Adb.OwnVariable("ADB_X") && Adb.OwnVariable("Android_Sdk_Root") && !Adb.OwnVariable("ANDROIDX") && !Adb.OwnVariable("SystemRoot"));
        var src = Src("Core/Phone/Adb.cs");
        var start = Body(src, "public static void StartIn(");
        check("P4: como admin o TEMP vem do AdminTemp (pasta feita com SafeDir dentro da do adb)", start.Contains("temp ??= Elevated ? AdminTemp(psi.WorkingDirectory) : null;")
            && Body(src, "static string AdminTemp(").Contains("SafeDir(tmp);"));
        check("P4: o adb arranca sempre pelo StartIn", Body(src, "static async Task<ProcResult> Run(string adb, string args").Contains("setup: psi => StartIn(psi, adb)"));
    }
}
