using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using SRT;
using SRT.Core;

// Segurança: DLLs, a chave da API, o aviso das estatísticas, o instalador, links e junções, o ADB e o owned.json. Sem admin, Steam nem rede. Cada bloco diz o que protege.
static class SecurityTests
{
    static bool Mklink(string args, string check)
    {
        var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c mklink " + args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
        p.WaitForExit(10000);
        return p.ExitCode == 0 && (File.Exists(check) || Directory.Exists(check));
    }

    /// <summary>The repo's root, from this file's path at build time (tests read the app's own XAML and docs).</summary>
    internal static string Repo([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetDirectoryName(Path.GetDirectoryName(here));

    static string WriteJson(string dir, string name, string json)
    {
        var f = Path.Combine(dir, name);
        File.WriteAllText(f, json);
        return f;
    }

    static bool Throws(Action a)
    {
        try { a(); return false; }
        catch { return true; }
    }

    // "--dll-search": corre num processo à parte (a pesquisa de DLLs muda para o processo todo)
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibraryW(string name);
    [DllImport("kernel32.dll")]
    static extern bool FreeLibrary(IntPtr h);

    public static int DllSearchChild(string name)
    {
        var before = LoadLibraryW(name);
        if (before != IntPtr.Zero) FreeLibrary(before);
        var locked = SRT.Program.LockDllSearch();
        var after = LoadLibraryW(name);
        var system = LoadLibraryW("version.dll");
        Console.WriteLine($"antes={(before != IntPtr.Zero ? 1 : 0)} trancado={(locked ? 1 : 0)} depois={(after != IntPtr.Zero ? 1 : 0)} system32={(system != IntPtr.Zero ? 1 : 0)}");
        return 0;
    }

    /// <summary>
    /// Respostas lidas inteiras têm teto (MaxResponseContentBufferSize: o GetStringAsync e o ReadAsStringAsync de uma resposta
    /// guardada param nele), e os envios com o ID (ideias, relatórios) não seguem 307/308, que reenviariam o corpo para outro sítio.
    /// </summary>
    static void LeiturasERedirecionamentos(CoreTests.CheckFn check)
    {
        string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { Repo(), "src" }.Concat(p).ToArray()));
        var comTeto = new (string Nome, string Texto, int Quantos)[]
        {
            ("Ideas.cs", Src("Core", "Ideas.cs"), 1), ("Regions.cs", Src("Core", "Network", "Regions.cs"), 1),
            ("PublicIp.cs", Src("Core", "Network", "PublicIp.cs"), 2), ("SteamProfiles.cs", Src("Core", "Steam", "SteamProfiles.cs"), 1),
            ("Updater.cs", Src("Core", "Updater.cs"), 1), ("MainWindow.NetworkTest.cs", Src("Views", "MainWindow.NetworkTest.cs"), 1),
        };
        var falta = comTeto.Where(f => System.Text.RegularExpressions.Regex.Matches(f.Texto, @"MaxResponseContentBufferSize = ").Count < f.Quantos).Select(f => f.Nome).ToList();
        check("Rede: as respostas lidas inteiras têm teto", falta.Count == 0, string.Join(", ", falta));
        var ideias = Src("Core", "Ideas.cs");
        var tele = Src("Core", "Telemetry.cs");
        var envio = tele[tele.IndexOf("static async Task<bool> PostNow", StringComparison.Ordinal)..];
        envio = envio[..envio.IndexOf("SendAsync", StringComparison.Ordinal)];
        check("Rede: ideias e relatórios não seguem redirecionamentos", ideias.Contains("AllowAutoRedirect = false") && envio.Contains("AllowAutoRedirect = false")
            && Ideas.MaxListBytes <= 4 * 1024 * 1024, "");
        // Pedidos a um só endereço certo (o nome da app no Discord, a lista de relays da Steam, o teste de rede, que leva a chave da
        // Web API da Steam): uma resposta que mande para outro sítio não é seguida
        const string semRedirecionar = "new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }";
        var seguem = new (string Nome, string Texto)[]
        {
            ("DiscordLook.cs (DiscordApps)", Src("Core", "DiscordLook.cs") is var dl ? dl[dl.IndexOf("public static class DiscordApps", StringComparison.Ordinal)..] : ""),
            ("Regions.cs", Src("Core", "Network", "Regions.cs")), ("MainWindow.NetworkTest.cs", Src("Views", "MainWindow.NetworkTest.cs")),
        }.Where(f => !f.Texto.Contains(semRedirecionar) || System.Text.RegularExpressions.Regex.IsMatch(f.Texto, @"new HttpClient\s*(\(\s*\))?\s*\{")).Select(f => f.Nome).ToList();
        check("Rede: o nome da app no Discord, os relays e o teste de rede não seguem redirecionamentos", seguem.Count == 0, string.Join(", ", seguem));
        // O envio das estatísticas só lê o estado e os cabeçalhos da resposta: o corpo nunca é lido inteiro, e tem teto se for
        var postNow = tele[tele.IndexOf("static async Task<bool> PostNow", StringComparison.Ordinal)..];
        postNow = postNow[..postNow.IndexOf("return false;   // kept for the next try", StringComparison.Ordinal)];
        check("Rede: o envio das estatísticas não lê a resposta inteira",
            envio.Contains("MaxResponseContentBufferSize = MaxAnswerBytes") && Telemetry.MaxAnswerBytes <= 64 * 1024
            && postNow.Contains("SendAsync(req, HttpCompletionOption.ResponseHeadersRead)") && !postNow.Contains("PostAsync")
            && !postNow.Contains("ReadAsStringAsync") && !postNow.Contains("ReadAsByteArrayAsync") && !postNow.Contains("ReadAsStreamAsync"), "");
    }

    /// <summary>
    /// O SteamPath do HKCU e o libraryfolders.vdf mudam-se sem admin: um \\servidor\pasta ali fazia a app (como admin) ir à rede antes
    /// de qualquer verificação. Só caminhos com letra de disco contam.
    /// </summary>
    static void CaminhosDaSteam(CoreTests.CheckFn check)
    {
        check("Steam: caminho com letra de disco conta", Steam.OnThisPc(@"C:\Program Files (x86)\Steam") && Steam.OnThisPc("D:/SteamLibrary"), "");
        var maus = new[] { @"\\192.0.2.1\steam", "//192.0.2.1/steam", @"\\?\C:\Steam", @"\\.\PhysicalDrive0", @"C:Steam", "Steam", "", null, "C:\\a\0b" };
        var aceites = maus.Where(Steam.OnThisPc).ToList();
        check("Steam: partilha de rede, dispositivo ou caminho relativo não contam", aceites.Count == 0, string.Join(" | ", aceites));
        var vdf = "\"libraryfolders\" { \"0\" { \"path\" \"E:\\\\Jogos\" } \"1\" { \"path\" \"\\\\\\\\192.0.2.1\\\\x\" } }";
        var libs = OwnedGames.Libraries(@"C:\Steam", vdf);
        check("Steam: a biblioteca numa partilha de rede fica de fora", libs.Count == 2 && libs[1] == @"E:\Jogos", string.Join(" | ", libs));
        var src = File.ReadAllText(Path.Combine(Repo(), "src", "Core", "Steam", "SteamAccounts.cs"));
        check("Steam: o SteamPath e as bibliotecas do FindCs2 passam pelo OnThisPc", src.Contains("if (OnThisPc(p) && Directory.Exists(p))")
            && src.Contains("n.Get(\"path\") is string path && OnThisPc(path)"), "");
    }

    /// <summary>
    /// A instalação copia o SRT_Dados antigo (log, definições, IDs) para o Program Files: a pasta da cópia nasce já só para admins
    /// (DataLock.Acl), em vez de ficar legível por todas as contas até ao arranque seguinte.
    /// </summary>
    static void DadosCopiadosFechados(CoreTests.CheckFn check, string tmp)
    {
        var src = File.ReadAllText(Path.Combine(Repo(), "src", "Core", "Installer.cs"));
        var install = src[src.IndexOf("public static (int Files, int Skipped, bool Kept) InstallData", StringComparison.Ordinal)..];
        var trancar = install.IndexOf("LockedFromStart(partial, target);", StringComparison.Ordinal);
        var copiar = install.IndexOf("CopyData(data, partial)", StringComparison.Ordinal);
        check("Instalar: a pasta da cópia dos dados nasce fechada, antes de entrar qualquer ficheiro", trancar > 0 && copiar > trancar, $"{trancar} {copiar}");
        if (!new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
        {
            var d = Path.Combine(tmp, "dados-fechados");
            check("Instalar: sem admin a pasta não é feita aqui (fica para o CopyData, como antes)", !Installer.LockedFromStart(d, tmp) && !Directory.Exists(d), "");
        }
        // Se a pasta não nasceu fechada, fecha-se logo depois da cópia, já com o nome final; se nem assim, fica no registo e o
        // arranque seguinte (DataLock.AtStart, sempre que a app abre) volta a tentar e regista o motivo
        var chamadas = new List<(string Dir, string App)>();
        string Fecha(string dir, string app, string resposta) { chamadas.Add((dir, app)); return resposta; }
        var pasta = Path.Combine(tmp, "Pickroute", "SRT_Dados");
        var app = Path.Combine(tmp, "Pickroute");
        check("Instalar: pasta que já nasceu fechada não se fecha outra vez",
            Installer.LockAfterCopy(pasta, app, true, true, (a, b) => Fecha(a, b, "x")) == null && chamadas.Count == 0, chamadas.Count.ToString());
        check("Instalar: sem admin não se tenta fechar (como no arranque)",
            Installer.LockAfterCopy(pasta, app, false, false, (a, b) => Fecha(a, b, "x")) == null && chamadas.Count == 0, chamadas.Count.ToString());
        check("Instalar: pasta que não nasceu fechada fecha-se depois da cópia",
            Installer.LockAfterCopy(pasta, app, false, true, (a, b) => Fecha(a, b, null)) == null && chamadas.Count == 1 && chamadas[0] == (pasta, app), chamadas.Count.ToString());
        check("Instalar: se nem assim fechar, devolve o motivo",
            Installer.LockAfterCopy(pasta, app, false, true, (a, b) => Fecha(a, b, "a link in the folder")) == "a link in the folder"
            && Installer.LockAfterCopy(pasta, app, false, true, (_, _) => throw new UnauthorizedAccessException("negado")) == "negado", "");
        var depois = install[..install.IndexOf("return (files, skipped, false);", StringComparison.Ordinal)];
        check("Instalar: o resultado do LockedFromStart é usado depois de a cópia ter o nome final",
            install.Contains("var locked = LockedFromStart(partial, target);")
            && depois.IndexOf("LockAfterCopy(toData, target, locked, Adb.Elevated);", StringComparison.Ordinal) > depois.IndexOf("Directory.Move(partial, toData);", StringComparison.Ordinal)
            && depois.IndexOf("Directory.Move(partial, toData);", StringComparison.Ordinal) > 0, "");
        var arranque = File.ReadAllText(Path.Combine(Repo(), "src", "App.xaml.cs"));
        check("Arranque: o DataLock fecha a pasta em cada arranque e regista porque não fechou",
            arranque.Contains("var why = DataLock.AtStart();") && arranque.Contains("if (why != null && Adb.Elevated) Log.Warn(\"The data folder: left readable as it was (\" + why + \").\");"), "");
    }

    /// <summary>
    /// O zip do relatório de erros vai para o Ambiente de Trabalho, uma pasta que outros programas mudam: escreve-se como as outras
    /// exportações (SafeFile.WriteExport), sem nunca passar por uma junção. Recusado ali, vai para a pasta de dados da app.
    /// </summary>
    static void ZipDoRelatorio(CoreTests.CheckFn check, string tmp)
    {
        var src = File.ReadAllText(Path.Combine(Repo(), "src", "Core", "Report.cs"));
        check("Relatório: o zip é escrito como as exportações (WriteExport), não pelo SafeFile.Write",
            src.Contains("SafeFile.WriteExport(path, bytes);") && !src.Contains("SafeFile.Write(path"), "");
        var normal = Path.Combine(tmp, "rel-normal");
        Directory.CreateDirectory(normal);
        var z1 = Report.Export("agora", "{}", null, null, null, normal, fallbackDir: Path.Combine(tmp, "nao-existe"));
        check("Relatório: numa pasta normal o zip fica lá", Path.GetDirectoryName(z1) == normal && File.Exists(z1), z1);
        var real = Path.Combine(tmp, "rel-real");
        var junta = Path.Combine(tmp, "rel-junta");
        var outra = Path.Combine(tmp, "rel-outra");
        Directory.CreateDirectory(real);
        Directory.CreateDirectory(outra);
        if (!Mklink($"/J \"{junta}\" \"{real}\"", junta)) { check("Relatório: junção de teste feita", false, "mklink /J falhou"); return; }
        var z2 = Report.Export("agora", "{}", null, null, null, junta, fallbackDir: outra);
        check("Relatório: pasta por uma junção é recusada e o zip vai para a pasta de dados",
            Path.GetDirectoryName(z2) == outra && File.Exists(z2) && Directory.GetFiles(real).Length == 0, z2);
        var msg = "";
        try { Report.Export("agora", "{}", null, null, null, junta, fallbackDir: junta); } catch (IOException ex) { msg = ex.Message; }
        check("Relatório: sem outra pasta, a junção dá erro e nada se escreve por ela", msg == SafeFile.ExportLinked && Directory.GetFiles(real).Length == 0, msg);
    }

    /// <summary>
    /// As fotos de conta vêm de um link que o perfil dá: o cliente delas não segue redirecionamentos (um 302 nunca leva a app para
    /// fora dos servidores de imagens da Steam) e o DownloadAvatar não guarda nada de uma resposta 3xx.
    /// </summary>
    static void AvataresSemRedirecionamentos(CoreTests.CheckFn check)
    {
        var src = File.ReadAllText(Path.Combine(Repo(), "src", "Core", "Steam", "SteamProfiles.cs"));
        var corpo = src[src.IndexOf("public static async Task<string> DownloadAvatar(", StringComparison.Ordinal)..];
        corpo = corpo[..corpo.IndexOf("\n    }", StringComparison.Ordinal)];
        check("Avatares: o download usa o cliente próprio e recusa um 3xx",
            corpo.Contains("AvatarHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead)") && !corpo.Contains(" Http.GetAsync")
            && corpo.Contains("(int)r.StatusCode is >= 300 and < 400 || !AvatarUrl(r.RequestMessage?.RequestUri?.AbsoluteUri)) return null;"), "");
        var criar = typeof(Steam).GetMethod("CreateAvatarHttp", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        check("Avatares: há um cliente próprio que se pode testar", criar != null, "");
        if (criar == null) return;
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        var pedidos = 0;
        var servidor = Task.Run(async () =>
        {
            while (true)
            try
            {
                using var c = await l.AcceptTcpClientAsync();
                Interlocked.Increment(ref pedidos);
                var s = c.GetStream();
                var buf = new byte[4096];
                var lido = "";
                while (!lido.Contains("\r\n\r\n")) { var n = await s.ReadAsync(buf); if (n == 0) break; lido += System.Text.Encoding.ASCII.GetString(buf, 0, n); }
                var resposta = $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{port}/outro.jpg\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes(resposta));
            }
            catch { return; }   // o l.Stop() no fim acaba a espera
        });
        try
        {
            using var http = (System.Net.Http.HttpClient)criar.Invoke(null, null)!;
            using var r = http.GetAsync($"http://127.0.0.1:{port}/a.jpg").GetAwaiter().GetResult();
            check("Avatares: um 302 não é seguido (chega como 302, um só pedido)", (int)r.StatusCode == 302 && pedidos == 1, $"{(int)r.StatusCode} {pedidos}");
        }
        catch (Exception ex) { check("Avatares: um 302 não é seguido (chega como 302, um só pedido)", false, ex.Message); }
        finally { l.Stop(); }
        _ = servidor;
    }

    public static void Run(CoreTests.CheckFn check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-seg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        LeiturasERedirecionamentos(check);
        CaminhosDaSteam(check);
        DadosCopiadosFechados(check, tmp);
        ZipDoRelatorio(check, tmp);
        AvataresSemRedirecionamentos(check);
        try
        {
            // Uma DLL posta ao lado do exe (ou na pasta atual) deixa de ser carregada pelo nome; as do System32 continuam
            {
                var name = "srtplantada" + Guid.NewGuid().ToString("N")[..6] + ".dll";
                var nextToExe = Path.Combine(AppContext.BaseDirectory, name);
                var inCwd = Path.Combine(tmp, name);
                var sys = Path.Combine(Environment.SystemDirectory, "version.dll");
                File.Copy(sys, nextToExe);
                File.Copy(sys, inCwd);
                try
                {
                    foreach (var (where, cwd) in new[] { ("ao lado do exe", AppContext.BaseDirectory), ("na pasta atual", tmp) })
                    {
                        if (where == "na pasta atual") File.Delete(nextToExe);
                        var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardOutput = true, WorkingDirectory = cwd, ArgumentList = { "--dll-search", name } });
                        var output = p.StandardOutput.ReadToEnd().Trim();
                        p.WaitForExit(20000);
                        check($"DLLs: plantada {where} carregava antes", output.Contains("antes=1"), output);
                        check($"DLLs: plantada {where} recusada depois do LockDllSearch", output.Contains("trancado=1") && output.Contains("depois=0") && output.Contains("system32=1"), output);
                    }
                }
                finally { try { File.Delete(nextToExe); } catch { } }
            }

            // Se o Windows não trancar a pesquisa de DLLs, como admin a app não arranca; sem admin e o --restore seguem
            {
                var none = Array.Empty<string>();
                check("DLLs: trancado como admin arranca", SRT.Program.DllSearchProblem(true, true, none) == null);
                var why = SRT.Program.DllSearchProblem(false, true, none);
                check("DLLs: não trancado como admin recusa, com o que fazer", why != null && why.Contains("didn't start") && why.Contains("--restore"), why);
                check("DLLs: não trancado sem admin segue", SRT.Program.DllSearchProblem(false, false, none) == null);
                check("DLLs: não trancado, --restore segue", SRT.Program.DllSearchProblem(false, true, new[] { "--RESTORE" }) == null);
                check("DLLs: não trancado, outro argumento não salva", SRT.Program.DllSearchProblem(false, true, new[] { "--demo", "--net-moved" }) != null);
                check("DLLs: não trancado, --restore depois do relançamento segue", SRT.Program.DllSearchProblem(false, true, new[] { "--net-moved", "--restore" }) == null);
                check("DLLs: quase --restore não salva", new[] { "--restore=1", " --restore", "-restore", "restore" }.All(a => SRT.Program.DllSearchProblem(false, true, new[] { a }) != null));
            }

            // A chave da Steam Web API fica cifrada (DPAPI) no settings.json; a da beta.7 em texto migra e some do disco
            {
                var f = Path.Combine(tmp, "settings.json");
                Store.Save(f, new Settings { SteamApiKey = "CHAVEDETESTE0123456789ABCDEF" });
                var raw = File.ReadAllText(f);
                var back = Store.Load(f, () => new Settings());
                check("API key: no disco não está em texto", !raw.Contains("CHAVEDETESTE") && raw.Contains("SteamApiKeySealed") && !raw.Contains("\"SteamApiKey\""), raw.Length.ToString());
                check("API key: lida de volta igual", back.SteamApiKey == "CHAVEDETESTE0123456789ABCDEF" && !back.ApiKeyLost && !back.ApiKeyMigrated);

                var old = Path.Combine(tmp, "settings-beta7.json");
                File.WriteAllText(old, "{ \"Mode\": \"servers\", \"SteamApiKey\": \" CHAVEANTIGA987 \" }");
                var mig = Store.Load(old, () => new Settings());
                check("API key: a da beta.7 em texto é lida e marcada para migrar", mig.SteamApiKey == "CHAVEANTIGA987" && mig.ApiKeyMigrated && !mig.ApiKeyLost);
                Store.Save(old, mig);
                Store.Save(old, mig);
                var after = File.ReadAllText(old) + File.ReadAllText(old + ".prev");
                check("API key: depois de 2 gravações, nem o ficheiro nem o .prev a têm em texto", !after.Contains("CHAVEANTIGA") && Store.Load(old, () => new Settings()).SteamApiKey == "CHAVEANTIGA987");

                var lost = Store.Load(WriteJson(tmp, "lost.json", "{ \"SteamApiKeySealed\": \"AQIDBAUGBwg=\" }"), () => new Settings());
                check("API key: cifrada noutro PC (ilegível) fica vazia e avisa", lost.SteamApiKey == null && lost.ApiKeyLost);
                var other = Store.Load(WriteJson(tmp, "other.json", $"{{ \"SteamApiKeySealed\": \"{Secret.Seal("X", "OutraCoisa")}\" }}"), () => new Settings());
                check("API key: um segredo de outro uso não serve", other.SteamApiKey == null && other.ApiKeyLost);
                var none = Store.Load(WriteJson(tmp, "none.json", "{ \"Mode\": \"servers\" }"), () => new Settings());
                check("API key: sem chave não avisa", none.SteamApiKey == null && !none.ApiKeyLost && !none.ApiKeyMigrated);
                foreach (var who in new[] { back, lost })
                {
                    var copy = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(who));
                    copy.ForgetApiKey();
                    var report = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(copy));
                    check($"API key: o bug report não leva o bloco cifrado nem o texto ({(who == lost ? "ilegível" : "normal")})", report["SteamApiKeySealed"] == null && report["SteamApiKey"] == null, report.ToJsonString().Length.ToString());
                }

                // O settings.json do .zip (Save bug report e o formulário Report a problem): sem a chave, o IP de casa, nada do que a
                // pessoa escreveu na página Discord (linhas, links dos botões e das imagens, o Application ID próprio, os presets) nem a
                // pasta da última cópia; os interruptores ficam, e as definições a sério não são tocadas
                {
                    var look = new SRT.Core.DiscordLook
                    {
                        Name = "NomeDoCanal", Details = "a jogar com o TimeExemplo", State = "linha de estado minha", LargeImage = "own", SmallImage = "own",
                        LargeUrl = "https://files.catbox.moe/exemplo1.png", SmallUrl = "https://files.catbox.moe/exemplo2.png", LargeText = "texto grande meu", SmallText = "texto pequeno meu",
                        LargeLink = "https://steamcommunity.com/id/perfilexemplo", OwnAppId = "123456789012345678", MenuDetails = "menu meu", MatchState = "partida minha",
                        Buttons = [new() { Label = "A minha Twitch", Url = "https://twitch.tv/canalexemplo" }, new() { Label = "Perfil Steam", Url = "https://steamcommunity.com/id/perfilexemplo" }],
                    };
                    var mine = new Settings
                    {
                        Mode = "all", DiscordPresence = true, DiscordShowProtection = true, LastHomeIp = "198.51.100.7", SteamApiKey = "CHAVEDOZIP123",
                        DiscordLook = look, LastBackupFile = @"D:\Copias da Familia Exemplo\pickroute-backup.zip",
                        DiscordProfiles = [new() { Name = "PresetDoCla", Look = new() { Details = "linha do preset", Buttons = [new() { Label = "Discord do cla", Url = "https://discord.gg/claexemplo" }] } }],
                    };
                    var json = SRT.Core.Report.SettingsJson(mine);
                    var leaked = new[] { "NomeDoCanal", "TimeExemplo", "linha de estado", "catbox", "texto grande", "texto pequeno", "perfilexemplo", "123456789012345678", "menu meu", "partida minha",
                        "Twitch", "twitch.tv", "PresetDoCla", "linha do preset", "claexemplo", "198.51.100.7", "CHAVEDOZIP123", "Familia Exemplo" }.Where(json.Contains).ToList();
                    var node = System.Text.Json.Nodes.JsonNode.Parse(json);
                    check("Bug report: o settings.json do .zip não leva nada do que foi escrito na página Discord, a chave, o IP de casa nem a pasta da cópia",
                        leaked.Count == 0 && node["DiscordProfiles"].AsArray().Count == 0 && node["DiscordLook"]["Buttons"].AsArray().Count == 0 && node["DiscordLook"]["OwnAppId"] == null
                        && node["LastHomeIp"] == null && node["LastBackupFile"] == null && node["SteamApiKeySealed"] == null, string.Join(", ", leaked));
                    check("Bug report: os interruptores ficam no .zip (o modo, Show CS2 on Discord) e o aspeto vai como o de origem",
                        node["Mode"].GetValue<string>() == "all" && node["DiscordPresence"].GetValue<bool>() && node["DiscordShowProtection"].GetValue<bool>()
                        && node["DiscordLook"].ToJsonString() == System.Text.Json.JsonSerializer.Serialize(new SRT.Core.DiscordLook()), node["DiscordLook"].ToJsonString());
                    check("Bug report: as definições a sério ficam como estavam", mine.DiscordLook == look && mine.DiscordLook.Buttons.Count == 2 && mine.DiscordProfiles.Count == 1
                        && mine.LastHomeIp == "198.51.100.7" && mine.SteamApiKey == "CHAVEDOZIP123" && mine.LastBackupFile != null);
                    // O nome do hotspot do telemóvel: com acentos o JSON escreve-o escapado (é) e as palavras tapadas não o apanhavam
                    var hotspot = new Settings { EgressAdapterId = "{4D36E972-E325-11CE-BFC1-08002BE10318}", EgressSsid = "Hotspot do Zé Café" };
                    var hjson = SRT.Core.Report.SettingsJson(hotspot);
                    check("Bug report: o settings.json do .zip não leva o nome do hotspot (nem escapado), as definições a sério guardam-no",
                        System.Text.Json.Nodes.JsonNode.Parse(hjson)["EgressSsid"] == null && !hjson.Contains("Hotspot") && !hjson.Contains("Caf")
                        && hotspot.EgressSsid == "Hotspot do Zé Café" && hjson.Contains("4D36E972"), hjson.Length > 400 ? hjson[..400] : hjson);
                    var views = File.ReadAllText(Path.Combine(Repo(), "src", "Views", "MainWindow.Report.cs"));
                    check("Bug report: Save bug report e o formulário usam essa cópia", views.Contains("var json = Report.SettingsJson(_s);") && !views.Contains("JsonSerializer.Serialize(_s)"));

                    // A pasta do utilizador guarda o nome antigo quando a conta muda de nome: o Log tem caminhos com ela ("Bug report saved: ...")
                    check("Bug report: o nome da pasta do utilizador sai do caminho, com ou sem barra no fim, e uma raiz não dá nome",
                        SRT.Core.Report.ProfileFolderName(@"C:\Users\Outra") == "Outra" && SRT.Core.Report.ProfileFolderName(@"C:\Users\Outra\") == "Outra"
                        && SRT.Core.Report.ProfileFolderName(@"C:\") == null && SRT.Core.Report.ProfileFolderName("") == null
                        && SRT.Core.Report.ProfileFolderName() == Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\')));
                    var line = SRT.Core.Report.Clean(@"12:00:00 OK  Bug report saved: C:\Users\Outra\Desktop\Pickroute-diagnostics-20261206-120000.zip", Array.Empty<string>(),
                        new[] { "Nome", SRT.Core.Report.ProfileFolderName(@"C:\Users\Outra") });
                    check("Bug report: a pasta do perfil com o nome antigo da conta fica escondida no registo do .zip", !line.Contains("Outra") && line.Contains(@"C:\Users\(hidden)\Desktop"), line);
                    var words = File.ReadAllText(Path.Combine(Repo(), "src", "Views", "MainWindow.Recording.cs"));
                    check("Bug report: as palavras pessoais levam o nome da pasta do perfil, além do utilizador de agora",
                        words.Contains("yield return Environment.UserName;") && words.Contains("yield return ProfileFolder;") && words.Contains("static readonly string ProfileFolder = Report.ProfileFolderName();"));
                }

                // A ilegível não se perde ao gravar; colar uma nova substitui-a e apaga o aviso
                var lf = Path.Combine(tmp, "lost.json");
                Store.Save(lf, lost);
                check("API key: ilegível guardada tal como estava ao gravar", File.ReadAllText(lf).Contains("AQIDBAUGBwg=") && Store.Load(lf, () => new Settings()).ApiKeyLost);
                lost.SteamApiKey = "CHAVENOVA555";
                Store.Save(lf, lost);
                var relost = Store.Load(lf, () => new Settings());
                check("API key: colar uma nova substitui a ilegível e apaga o aviso", !lost.ApiKeyLost && relost.SteamApiKey == "CHAVENOVA555" && !relost.ApiKeyLost && !File.ReadAllText(lf).Contains("AQIDBAUGBwg="));

                // Os dois nomes no mesmo ficheiro, nas duas ordens: o texto antigo ganha e não há falso aviso
                var a1 = Store.Load(WriteJson(tmp, "both1.json", "{ \"SteamApiKey\": \"PLANA1\", \"SteamApiKeySealed\": \"AQIDBAUGBwg=\" }"), () => new Settings());
                var a2 = Store.Load(WriteJson(tmp, "both2.json", "{ \"SteamApiKeySealed\": \"AQIDBAUGBwg=\", \"SteamApiKey\": \"PLANA2\" }"), () => new Settings());
                check("API key: texto e cifra ilegível, nas duas ordens, fica o texto sem aviso", a1.SteamApiKey == "PLANA1" && a1.ApiKeyMigrated && !a1.ApiKeyLost && a2.SteamApiKey == "PLANA2" && a2.ApiKeyMigrated && !a2.ApiKeyLost,
                    $"{a1.SteamApiKey}/{a1.ApiKeyLost} {a2.SteamApiKey}/{a2.ApiKeyLost}");
                var blank = Store.Load(WriteJson(tmp, "blank.json", "{ \"SteamApiKey\": \"   \" }"), () => new Settings());
                check("API key: texto só com espaços não migra nem avisa", blank.SteamApiKey == null && !blank.ApiKeyMigrated && !blank.ApiKeyLost);

                // Um settings.json e um .prev da beta.7, os dois com a chave em texto
                var b7 = Path.Combine(tmp, "b7", "settings.json");
                Directory.CreateDirectory(Path.GetDirectoryName(b7)!);
                File.WriteAllText(b7, "{ \"SteamApiKey\": \"CHAVEB7NOVA\" }");
                File.WriteAllText(b7 + ".prev", "{ \"SteamApiKey\": \"CHAVEB7VELHA\" }");
                var s7 = Store.Load(b7, () => new Settings());
                Store.Save(b7, s7);
                Store.Save(b7, s7);
                check("API key: o .prev da beta.7 também perde o texto", !File.ReadAllText(b7).Contains("CHAVEB7") && !File.ReadAllText(b7 + ".prev").Contains("CHAVEB7"));
            }

            // beta.8 (o195): estatísticas com aviso antes da app abrir. Desde a 1.0.0 já não são obrigatórias: Send stats ou Don't send (Accept ou Turn off até à 1.1.0), e a app abre nos dois
            {
                var tf = Path.Combine(tmp, "telemetry.json");
                (string, string, Dictionary<string, int>) Now() => ("cs2open", "none", new());
                Telemetry.Start(false, Now, false, tf);
                check("Telemetria: sem resposta não envia nem cria o ID", !Telemetry.Running && !File.Exists(tf));

                // Turn off (ou Escape): a pergunta não cria seja o que for; nem settings, nem telemetry.json, nem a pasta
                var fresh = Path.Combine(tmp, "quit", "SRT_Dados");
                var asked = 0;
                var go = App.StatsGate(Array.Empty<string>(), () => { asked++; return false; }, Path.Combine(fresh, "settings.json"));
                check("Telemetria: Turn off (ou Escape) abre a app, sem enviar nem criar nada, e fica guardado como desligado", go is { Go: true, JustAccepted: true, Off: true } && asked == 1 && !Directory.Exists(Path.GetDirectoryName(fresh)!) && !Telemetry.Running);
                // 1.1.2 (M3): só a build de desenvolvimento tem demo; na pública o --demo não muda nada e o aviso aparece
                var demoAsked = 0;
                var demoGo = App.StatsGate(new[] { "--demo" }, () => { demoAsked++; return false; }, Path.Combine(fresh, "settings.json")).Go;
                check("Telemetria: o demo não pergunta (e na build pública não há demo: pergunta)", demoGo && demoAsked == (AppIds.Args.IsDemo(new[] { "--demo" }) ? 0 : 1) && asked == 1);
                // Quem vem da beta.7 (sem campo) e da beta.8 de teste (UsageStats sim ou não) vê o aviso; quem aceitou não volta a ver
                foreach (var (name, json) in new[] { ("b7", "{ \"Mode\": \"servers\" }"), ("b8-sim", "{ \"UsageStats\": true }"), ("b8-nao", "{ \"UsageStats\": false }"), ("estragado", "{ nao é json") })
                    check($"Telemetria: settings {name} vê o aviso", !App.StatsAcceptedIn(WriteJson(tmp, $"s-{name}.json", json)) && !Store.Load(Path.Combine(tmp, $"s-{name}.json"), () => new Settings()).StatsAccepted);
                var accepted = Path.Combine(tmp, "s-aceite.json");
                Store.Save(accepted, new Settings { StatsAccepted = true, StatsNotice = Telemetry.NoticeVersion });
                check("Telemetria: Accept fica guardado e não volta a perguntar", App.StatsAcceptedIn(accepted)
                    && App.StatsGate(Array.Empty<string>(), () => { asked++; return false; }, accepted).Go && asked == 1);
                // beta.9: quem aceitou o aviso da beta.8 (ID novo todos os dias) vê-o uma vez mais, com o que mudou; não conta como 1.º arranque
                var b8 = WriteJson(tmp, "s-b8-aceite.json", "{ \"StatsAccepted\": true }");
                check("Telemetria: aceite na beta.8 volta a ver o aviso uma vez", App.StatsNoticeIn(b8) == 1 && !App.StatsAcceptedIn(b8)
                    && App.StatsGate(Array.Empty<string>(), () => { asked++; return true; }, b8) is { Go: true, AskedAgain: true } && asked == 2);
                check("Telemetria: o aviso de novo diz que o ID passou a ficar", Telemetry.NoticeChanged.Contains("kept for this install") && Telemetry.NoticeVersion >= 3);
                // beta.10: quem aceitou o aviso da beta.9 (só ao abrir e fechar) vê-o uma vez mais, com os 30 minutos
                var b9 = WriteJson(tmp, "s-b9-aceite.json", "{ \"StatsAccepted\": true, \"StatsNotice\": 2 }");
                check("Telemetria: aceite na beta.9 volta a ver o aviso uma vez, com os 30 minutos", !App.StatsAcceptedIn(b9)
                    && App.StatsGate(Array.Empty<string>(), () => { asked++; return true; }, b9) is { Go: true, AskedAgain: true } && asked == 3
                    && Telemetry.NoticeChanged.Contains("every 30 minutes"));

                // O ID (beta.9): aleatório, feito uma vez por instalação e guardado; um de antes da beta.9 (o diário da beta.8, o fixo da beta.7) é trocado
                var id1 = Telemetry.InstallId(null, false);
                check("Telemetria: ID da instalação fica o mesmo (dias, arranques)", Telemetry.InstallId(id1, true) == id1 && System.Text.RegularExpressions.Regex.IsMatch(id1, "^[0-9a-f]{32}$"));
                check("Telemetria: ID aleatório, dois PCs não têm o mesmo", Telemetry.InstallId(null, false) != Telemetry.InstallId(null, false));
                check("Telemetria: ID de antes da beta.9 ou estragado é trocado", Telemetry.InstallId(id1, false) != id1 && Telemetry.InstallId("nope", true) != "nope");
                // telemetry.json da beta.7/8: o ID antigo é gravado por cima logo à 1.ª leitura; o Mine fica; depois fica sempre o mesmo
                File.WriteAllText(tf, "{ \"Id\": \"0123456789abcdef0123456789abcdef\", \"Day\": \"2026-11-01\", \"Mine\": true, \"Clicks\": { \"ChangeIp_Click\": 3 } }");
                Telemetry.EnsureId(tf);
                var t1 = File.ReadAllText(tf);
                Telemetry.EnsureId(tf);
                var t2 = File.ReadAllText(tf);
                var idOf = (string t) => System.Text.RegularExpressions.Regex.Match(t, "\"Id\": \"([0-9a-f]{32})\"").Groups[1].Value;
                check("Telemetria: o ID da beta.7/8 nunca mais é usado", !t1.Contains("0123456789abcdef") && t1.Contains("\"Mine\": true") && t1.Contains("\"Install\": true"), t1);
                check("Telemetria: depois fica o mesmo ID", idOf(t1) != "" && idOf(t1) == idOf(t2), t2);
                // revisão: nem no .prev (o Store.Save guarda o ficheiro de antes)
                var prev = File.Exists(tf + ".prev") ? File.ReadAllText(tf + ".prev") : "";
                check("Telemetria: o .prev também não guarda o ID de antes da beta.9", !prev.Contains("0123456789abcdef"), prev);
                // revisão: os tamanhos das listas vão por intervalos, nunca o número exato
                check("Telemetria: tamanhos das listas por intervalos", new[] { 0, 1, 2, 5, 6, 20, 21, 100, 101, 5000 }.Select(Telemetry.Band).SequenceEqual(new[] { 0, 1, 2, 2, 6, 6, 21, 21, 101, 101 }));
                // revisão: settings.json estragado com o .prev aceite não volta a mostrar o aviso (como o Store.Load)
                var est = WriteJson(tmp, "s-est.json", "{ estragado");
                File.WriteAllText(est + ".prev", "{ \"StatsAccepted\": true }");
                File.WriteAllText(est + ".prev", $"{{ \"StatsAccepted\": true, \"StatsNotice\": {Telemetry.NoticeVersion} }}");
                check("Telemetria: settings estragado com o .prev aceite não pergunta outra vez", App.StatsAcceptedIn(est) && !File.Exists(Directory.GetFiles(tmp, "s-est.json.broken*").FirstOrDefault() ?? "x"));

                // O texto (beta.9, ID fixo = pseudónimo no RGPD): obrigatório, a lista do que vai, e nunca chama anónimo ao relatório com ID.
                // "anonymous" só onde é verdade: o mapa de calor e o relatório de ambiente, sem ID.
                var n = Telemetry.NoticeText;
                var primeira = n[..n.IndexOf('\n')];
                check("Telemetria: o aviso diz que se pode desligar e nunca chama anónimo ao relatório com ID", Telemetry.NoticeTitle == "Usage stats" && n.Contains("turn them off in Settings") && !n.Contains("required")
                    && primeira.Contains("usage stats") && !primeira.Contains("anonymous", StringComparison.OrdinalIgnoreCase)
                    && n.Contains("random ID made for this install, with no name")
                    && n.Split('\n').Where(l => l.Contains("anonymous", StringComparison.OrdinalIgnoreCase)).All(l => l.Contains("coarse grid") || l.Contains("no ID")));
                check("Telemetria: o texto do Settings não chama anónimo ao relatório com ID", File.ReadAllText(Path.Combine(Repo(), "src", "MainWindow.xaml"))
                    is var xs && xs.Contains("Text=\"A random ID made for this install, with no name") && !xs.Contains("required while the app is in beta") && !xs.Contains("Anonymous usage stats"));
                check("Telemetria: o aviso diz o que vai e o que nunca vai", n.Contains("random ID made for this install") && n.Contains("Delete my stats") && n.Contains("country") && n.Contains("errors")
                    && n.Contains("Never IPs, servers, accounts") && n.Contains("Don't send turns off the usage stats"));
            }

            // O instalador. Oferecido só quando a pasta da app é o problema; copia o próprio exe e o SRT_Dados sem links
            {
                var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                check("Instalar: oferecido numa pasta do utilizador", Installer.Offer(tmp));
                check("Instalar: não oferecido já na pasta de instalação nem em Program Files", !Installer.Offer(tmp, tmp) && !Installer.Offer(programFiles));
                check("Instalar: destino numa pasta do utilizador recusado", Installer.TargetProblem(Path.Combine(tmp, "CS2 IP Changer")) != null && Installer.TargetProblem(tmp) != null);
                check("Instalar: destino novo em Program Files aceite", Installer.TargetProblem(Path.Combine(programFiles, "srt-nao-existe-" + Guid.NewGuid().ToString("N")[..6])) == null);
                check("Instalar: Install para uma pasta do utilizador não copia nada", Throws(() => Installer.Install(tmp, Path.Combine(tmp, "destino"), "0.1.0-beta.8")) && !Directory.Exists(Path.Combine(tmp, "destino")));

                // A janela só abre na cópia de ProgramData, e só com uma pasta de origem completa que existe
                var stage = Path.Combine(tmp, "stage");
                Directory.CreateDirectory(stage);
                check("Instalar: a cópia preparada lê a pasta de origem", Installer.StagedSource(new[] { AppIds.Args.InstallFrom, tmp + "\\", AppIds.Args.NetMoved }, stage + "\\", stage) == tmp);
                check("Instalar: fora da pasta preparada o argumento não conta", Installer.StagedSource(new[] { AppIds.Args.InstallFrom, tmp }, tmp, stage) == null);
                check("Instalar: origem relativa, que não existe ou em falta não conta", Installer.StagedSource(new[] { AppIds.Args.InstallFrom, "Downloads" }, stage, stage) == null
                    && Installer.StagedSource(new[] { AppIds.Args.InstallFrom, Path.Combine(tmp, "nao-existe") }, stage, stage) == null && Installer.StagedSource(new[] { AppIds.Args.InstallFrom }, stage, stage) == null);
                check("Instalar: a pasta preparada fica em ProgramData\\Pickroute", Installer.StageDir.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), StringComparison.OrdinalIgnoreCase)
                    && Installer.StageDir.EndsWith(@"Pickroute\install", StringComparison.OrdinalIgnoreCase));

                // Nunca leva uma versão instalada para trás
                check("Instalar: mais nova, ou igual e o mesmo ficheiro, fica; mais antiga ou nenhuma é substituída", Installer.KeepExe("0.1.0-beta.9", "0.1.0-beta.8", () => false)
                    && Installer.KeepExe("0.1.0-beta.8", "0.1.0-beta.8+dev", () => true)
                    && !Installer.KeepExe("0.1.0-beta.7", "0.1.0-beta.8", () => true) && !Installer.KeepExe(null, "0.1.0-beta.8", () => true) && !Installer.KeepExe("lixo", "0.1.0-beta.8", () => true));

                var inst = Path.Combine(tmp, "inst");
                Directory.CreateDirectory(inst);
                var exe = Path.Combine(inst, "CS2IPChanger.exe");
                using (var self = Installer.OpenSelf())
                {
                    check("Instalar: o exe aberto é o que está a correr", self.Length > 0);
                    Installer.CopyExe(self, exe);
                }
                check("Instalar: a cópia do exe é igual byte a byte", Updater.Sha256Of(exe) == Updater.Sha256Of(Environment.ProcessPath!));
                using (var busy = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.None))
                using (var self = Installer.OpenSelf())
                {
                    var msg = "";
                    try { Installer.CopyExe(self, exe); } catch (Exception ex) { msg = ex.Message; }
                    check("Instalar: exe em uso no destino dá uma mensagem clara e não deixa .tmp", msg.Contains("in use") && !File.Exists(exe + ".tmp"), msg);
                }

                // SRT_Dados: ficheiros normais e subpastas vão; junção, hard link e link simbólico ficam de fora
                var src = Path.Combine(tmp, "dados-origem");
                var secret = Path.Combine(tmp, "segredo");
                Directory.CreateDirectory(Path.Combine(src, "profiles", "sessions"));
                Directory.CreateDirectory(secret);
                File.WriteAllText(Path.Combine(secret, "senha.txt"), "nao copiar");
                File.WriteAllText(Path.Combine(src, "settings.json"), "{}");
                File.WriteAllText(Path.Combine(src, "profiles", "sessions", "765.bin"), "x");
                var linked = Mklink($"/J \"{Path.Combine(src, "junta")}\" \"{secret}\"", Path.Combine(src, "junta"))
                    & Mklink($"/H \"{Path.Combine(src, "duro.txt")}\" \"{Path.Combine(secret, "senha.txt")}\"", Path.Combine(src, "duro.txt"));
                // O link simbólico pede admin ou o modo de programador; sem isso a parte dele salta
                var symbolic = Mklink($"\"{Path.Combine(src, "simbolico.txt")}\" \"{Path.Combine(secret, "senha.txt")}\"", Path.Combine(src, "simbolico.txt"));
                if (!symbolic) Console.WriteLine("SALTO Instalar: link simbólico de teste (precisa de admin ou do modo de programador)");
                check("Instalar: links de teste criados", linked);
                var dst = Path.Combine(tmp, "dados-destino");
                var (files, skipped) = Installer.CopyData(src, dst);
                var copied = Directory.GetFiles(dst, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dst, f)).OrderBy(f => f).ToList();
                check("Instalar: SRT_Dados copiado sem junção, hard link nem link simbólico", files == 2 && skipped == (symbolic ? 3 : 2)
                    && copied.SequenceEqual(new[] { Path.Combine("profiles", "sessions", "765.bin"), "settings.json" })
                    && !copied.Any(f => File.ReadAllText(Path.Combine(dst, f)).Contains("nao copiar")), $"{files}/{skipped}: {string.Join(", ", copied)}");
                check("Instalar: a origem fica como estava", File.Exists(Path.Combine(src, "settings.json")) && File.Exists(Path.Combine(secret, "senha.txt")));

                // A própria pasta de origem trocada por uma junção não é seguida (nada de outros sítios vai parar a Program Files)
                var rootLink = Path.Combine(tmp, "dados-juncao");
                if (Mklink($"/J \"{rootLink}\" \"{secret}\"", rootLink))
                {
                    var r = Installer.CopyData(rootLink, Path.Combine(tmp, "dados-destino2"));
                    check("Instalar: SRT_Dados que é uma junção não é copiado", r == (-1, 0) && !Directory.Exists(Path.Combine(tmp, "dados-destino2")), r.ToString());
                    // Segunda revisão: e o InstallData diz claramente que não copiou nada, em vez de "1 ficheiro deixado de fora"
                    var from5 = Path.Combine(tmp, "orig5");
                    Directory.CreateDirectory(from5);
                    if (Mklink($"/J \"{Path.Combine(from5, "SRT_Dados")}\" \"{secret}\"", Path.Combine(from5, "SRT_Dados")))
                    {
                        var msg5 = "";
                        try { Installer.InstallData(from5, Path.Combine(tmp, "dest5")); } catch (IOException ex) { msg5 = ex.Message; }
                        check("Instalar: SRT_Dados recusado inteiro diz o que fazer e não deixa .partial", msg5.Contains("wasn't copied") && msg5.Contains("yourself")
                            && !Directory.Exists(Path.Combine(tmp, "dest5", "SRT_Dados.partial")) && !Directory.Exists(Path.Combine(tmp, "dest5", "SRT_Dados")), msg5);
                        Directory.Delete(Path.Combine(from5, "SRT_Dados"));
                    }
                    Directory.Delete(rootLink);
                }
                else check("Instalar: junção de teste criada", false);

                // Um owned.json posto na pasta antiga não passa a ser de confiança; restos de gravações também não vão
                var src3 = Path.Combine(tmp, "dados3");
                Directory.CreateDirectory(src3);
                foreach (var f in new[] { "owned.json", "running.flag", "settings.json.tmp", "settings.json.broken-20261101-120000", "settings.json", "settings.json.prev",
                    "owned.json.prev", "servers.json.bak", "crash-send.json", "crash-report.json" })
                    File.WriteAllText(Path.Combine(src3, f), "{}");
                var dst3 = Path.Combine(tmp, "dados3-destino");
                Installer.CopyData(src3, dst3);
                var got3 = Directory.GetFiles(dst3).Select(Path.GetFileName).OrderBy(f => f).ToList();
                // Os .prev ficam de fora: o Store.Load cai neles com o ficheiro estragado ou em falta, e passariam sem o filtro
                // (um settings.json.prev com "Abrir com o CS2" como admin, um owned.json.prev com rotas que não são da app).
                // A fila de relatórios de erro também: iria sem pergunta
                check("Instalar: owned.json, running.flag, .tmp, .broken, .prev, .bak e a fila de relatórios ficam de fora", got3.SequenceEqual(new[] { "settings.json" }), string.Join(", ", got3));
                check("Instalar: os nomes da fila de relatórios são os da app", AppIds.Files.CrashOutbox == "crash-send.json" && AppIds.Files.CrashPending == "crash-report.json", "");

                // Uma cópia cortada a meio (.partial) não conta como SRT_Dados feito; com SRT_Dados no destino, fica o de lá
                var from4 = Path.Combine(tmp, "orig4");
                var to4 = Path.Combine(tmp, "dest4");
                Directory.CreateDirectory(Path.Combine(from4, "SRT_Dados"));
                File.WriteAllText(Path.Combine(from4, "SRT_Dados", "settings.json"), "{}");
                Directory.CreateDirectory(Path.Combine(to4, "SRT_Dados.partial"));
                File.WriteAllText(Path.Combine(to4, "SRT_Dados.partial", "meio.json"), "x");
                var d4 = Installer.InstallData(from4, to4);
                check("Instalar: um .partial antigo é refeito e acaba como SRT_Dados", d4 == (1, 0, false) && File.Exists(Path.Combine(to4, "SRT_Dados", "settings.json"))
                    && !File.Exists(Path.Combine(to4, "SRT_Dados", "meio.json")) && !Directory.Exists(Path.Combine(to4, "SRT_Dados.partial")), d4.ToString());
                // A pasta antiga é gravável sem admin: um settings.json posto lá por outro programa chega como o de uma cópia de outra
                // pessoa (proteção não baixa, programas com o CS2 desligados e sem admin, estatísticas perguntadas outra vez)
                var from6 = Path.Combine(tmp, "orig6");
                Directory.CreateDirectory(Path.Combine(from6, "SRT_Dados"));
                File.WriteAllText(Path.Combine(from6, "SRT_Dados", "settings.json"), "{\"Mode\":\"home\",\"LockCs2\":false,\"StatsAccepted\":true,\"Language\":\"es\","
                    + "\"openWithCs2\":[{\"Path\":\"C:\\\\x.exe\",\"Enabled\":true,\"AsAdmin\":true}],\"ProfileAutoTemplateId\":\"t1\"}");
                var to6 = Path.Combine(tmp, "dest6");
                Installer.InstallData(from6, to6);
                Store.TryParse<Settings>(File.ReadAllText(Path.Combine(to6, "SRT_Dados", "settings.json")), out var s6);
                check("Instalar: as definições da pasta antiga vêm domadas (proteção, Abrir com o CS2, estatísticas, modelo)",
                    s6 != null && s6.Mode != "home" && s6.LockCs2 && !s6.StatsAccepted && s6.Language == "es" && s6.OpenWithCs2.Count == 1
                    && !s6.OpenWithCs2[0].Enabled && !s6.OpenWithCs2[0].AsAdmin && s6.ProfileAutoTemplateId == null, File.ReadAllText(Path.Combine(to6, "SRT_Dados", "settings.json")));
                var from7 = Path.Combine(tmp, "orig7");
                Directory.CreateDirectory(Path.Combine(from7, "SRT_Dados"));
                File.WriteAllText(Path.Combine(from7, "SRT_Dados", "settings.json"), "{\"Mode\":\"servers\",\"mode\":\"home\"}");
                var to7 = Path.Combine(tmp, "dest7");
                Installer.InstallData(from7, to7);
                check("Instalar: umas definições com um nome repetido ficam de lado e a app começa do zero",
                    !File.Exists(Path.Combine(to7, "SRT_Dados", "settings.json")) && File.Exists(Path.Combine(to7, "SRT_Dados", "settings.json" + AppIds.Files.BrokenMark + "outside")), "");
                // Um setup.txt na pasta antiga (sem settings.json) não chega à instalação: o primeiro arranque leria dele o "sim" às
                // estatísticas e o Check for updates sem perguntar
                var from8 = Path.Combine(tmp, "orig8");
                Directory.CreateDirectory(Path.Combine(from8, "SRT_Dados"));
                File.WriteAllText(Path.Combine(from8, "SRT_Dados", AppIds.Files.Setup), "lang=auto;parts=phone;stats=on;count=on;check=off");
                File.WriteAllText(Path.Combine(from8, "SRT_Dados", "accounts.json"), "[]");
                var to8 = Path.Combine(tmp, "dest8");
                var d8 = Installer.InstallData(from8, to8);
                var data8 = Path.Combine(to8, "SRT_Dados");
                check("Instalar: o setup.txt da pasta antiga não é copiado (estatísticas e atualizações não chegam sem perguntar)",
                    Installer.Skip(AppIds.Files.Setup) && Installer.Skip("SETUP.TXT") && d8 == (1, 0, false) && File.Exists(Path.Combine(data8, "accounts.json"))
                    && !File.Exists(Path.Combine(data8, AppIds.Files.Setup))
                    && Setup.ReadNew(Path.Combine(data8, AppIds.Files.Setup), Path.Combine(data8, AppIds.Files.Settings)) == null, d8.ToString());

                // Segunda revisão: o SRT_Dados do destino está numa pasta do utilizador aqui (tmp), como um movido em vez de copiado
                var msg4 = "";
                try { Installer.InstallData(from4, to4); } catch (IOException ex) { msg4 = ex.Message; }
                check("Instalar: SRT_Dados no destino que outros podem mudar não é aceite, diz o que fazer", msg4.Contains("moved there instead of copied"), msg4);

                // Como admin ao lado de um exe que outros mudam (--restore em Downloads), nada se escreve no SRT_Dados
                var logFile = Paths.File("registo.log");
                var before = File.Exists(logFile) ? new FileInfo(logFile).Length : -1;
                Paths.ReadOnly = true;
                try
                {
                    Log.Info("teste ReadOnly: esta linha não vai para o ficheiro");
                    var after = File.Exists(logFile) ? new FileInfo(logFile).Length : -1;
                    check("Só leitura: o Log não escreve no ficheiro e as escritas no SRT_Dados falham", after == before
                        && Throws(() => Paths.NoLink(Paths.File("x.json"))) && Throws(() => Store.Save(Path.Combine(tmp, "ro.json"), new { a = 1 })) && !File.Exists(Path.Combine(tmp, "ro.json")));
                }
                finally { Paths.ReadOnly = false; }

                // Segunda revisão: a pasta preparada ocupada (janela Install aberta) é reconhecida; Stage numa pasta do utilizador recusa
                var busyDir = Path.Combine(tmp, "busy");
                Directory.CreateDirectory(busyDir);
                check("Instalar: sem cópia preparada não está ocupada", !Installer.StageBusy(busyDir));
                File.WriteAllText(Path.Combine(busyDir, AppIds.ExeName), "x");
                using (new FileStream(Path.Combine(busyDir, AppIds.ExeName), FileMode.Open, FileAccess.Read, FileShare.Read))
                    check("Instalar: cópia preparada em uso está ocupada", Installer.StageBusy(busyDir));
                if (new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
                    using (var self = Installer.OpenSelf())
                    {
                        var stagedExe = Installer.Stage(self, Path.Combine(tmp, "stage-ok", "install"));
                        check("Instalar: a cópia preparada é igual e fica numa pasta só de admins", Updater.Sha256Of(stagedExe) == Updater.Sha256Of(Environment.ProcessPath!)
                            && Adb.AdminOnly(Path.GetDirectoryName(stagedExe)!) && !File.Exists(stagedExe + ".tmp"));
                    }
                else Console.WriteLine("SALTO Instalar: cópia preparada (precisa de admin)");

                var text = SRT.Program.InstallText(@"C:\Users\x\Downloads", @"C:\Program Files\CS2 IP Changer", false);
                check("Instalar: o texto diz porquê, para onde e que nada é movido", text.Contains(@"C:\Users\x\Downloads") && text.Contains(@"C:\Program Files\CS2 IP Changer")
                    && text.Contains("SRT_Dados") && text.Contains("Nothing in that folder is moved or deleted"));
                check("Instalar: com SRT_Dados no destino, diz que fica o de lá", SRT.Program.InstallText("a", "b", true).Contains("isn't copied"));
                check("Instalar: o texto diz quando fica uma versão mais nova e quando substitui uma antiga",
                    SRT.Program.InstallText("a", "b", false, "0.1.0-beta.9", "0.1.0-beta.8").Contains("Install keeps it")
                    && SRT.Program.InstallText("a", "b", false, "0.1.0-beta.7", "0.1.0-beta.8").Contains("replaces version 0.1.0-beta.7"));

                // Ponto 7: o resultado do --restore na janela da app diz o mesmo que a caixa do Windows dizia
                var ok = SRT.App.RestoredText(null, false);
                var bad = SRT.App.RestoredText("route 203.0.113.37/32", true);
                check("Mensagens: --restore limpo", ok.Title == "Network restored" && ok.Text.Contains("are gone") && !ok.Text.Contains("Another copy"));
                check("Mensagens: --restore com restos e outra cópia aberta", bad.Title == "Network not fully restored" && bad.Text.Contains("Couldn't remove: route 203.0.113.37/32")
                    && bad.Text.Contains("Restart the PC") && bad.Text.Contains("Another copy of the app is still running"));
                check("Mensagens: só outra cópia aberta não é limpo", SRT.App.RestoredText(null, true).Title == "Network not fully restored");
            }

            // Como admin, a app não arranca de uma pasta que um programa sem admin pode mudar (Downloads, Ambiente de trabalho)
            {
                var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                var why = SRT.Program.FolderProblem(tmp, Path.Combine(tmp, "SRT_Dados"));
                check("Pasta: do utilizador recusada, com o que fazer", why != null && why.Contains(tmp) && why.Contains(@"C:\Program Files\Pickroute"), why);
                check("Pasta: Program Files passa", SRT.Program.FolderProblem(programFiles, Path.Combine(programFiles, "nao-existe-SRT_Dados")) == null);
                var data = Path.Combine(tmp, "SRT_Dados");
                Directory.CreateDirectory(data);
                var whyData = SRT.Program.FolderProblem(programFiles, data);
                check("Pasta: SRT_Dados movido (do utilizador) recusado", whyData != null && whyData.Contains(data) && whyData.Contains("moved instead of copied"), whyData);
            }

            // As variáveis do runtime que carregam código (profiler, porta de diagnóstico, outro GC) nunca chegam à cópia que corre
            {
                var names = new[] { "CORECLR_ENABLE_PROFILING", "CORECLR_PROFILER", "CORECLR_PROFILER_PATH_64", "COR_PROFILER", "COMPlus_GCName", "DOTNET_DiagnosticPorts",
                    "dotnet_EnableDiagnostics", "DOTNET_BUNDLE_EXTRACT_BASE_DIR", "PATH", "CORECLRX", "TEMP" };
                var got = SRT.Program.RuntimeVars(names);
                var want = new[] { "CORECLR_ENABLE_PROFILING", "CORECLR_PROFILER", "CORECLR_PROFILER_PATH_64", "COR_PROFILER", "COMPlus_GCName", "DOTNET_DiagnosticPorts", "dotnet_EnableDiagnostics" };
                check("Ambiente: profiler, diagnóstico e GC apanhados; a pasta de extração e o resto ficam", got.SequenceEqual(want), string.Join(",", got));
                var psi = new ProcessStartInfo("x.exe");
                psi.Environment["CORECLR_PROFILER"] = "{00000000-0000-0000-0000-000000000001}";
                psi.Environment["CORECLR_PROFILER_PATH"] = @"C:\Users\x\evil.dll";
                psi.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = @"C:\ProgramData\CS2IPChanger\net";
                foreach (var k in SRT.Program.RuntimeVars(psi.Environment.Keys)) psi.Environment.Remove(k);
                check("Ambiente: o relançamento vai sem o profiler", !psi.Environment.ContainsKey("CORECLR_PROFILER") && !psi.Environment.ContainsKey("CORECLR_PROFILER_PATH")
                    && psi.Environment.ContainsKey("DOTNET_BUNDLE_EXTRACT_BASE_DIR") && psi.Environment.ContainsKey("PATH"));
            }

            // Nada se escreve através de uma junção ou de um hard link (o processo é admin)
            {
                var target = Path.Combine(tmp, "alvo");
                Directory.CreateDirectory(target);
                var link = Path.Combine(Paths.Data, "srt-teste-juncao-" + Guid.NewGuid().ToString("N")[..6]);
                if (Mklink($"/J \"{link}\" \"{target}\"", link))
                {
                    try
                    {
                        check("Links: Store.Save por uma junção em SRT_Dados recusado", Throws(() => Store.Save(Path.Combine(link, "x.json"), new { a = 1 })) && !File.Exists(Path.Combine(target, "x.json")));
                        check("Links: NoLink apanha a junção a meio do caminho", Throws(() => Paths.NoLink(Path.Combine(link, "sub", "y.txt"))));
                    }
                    finally { Directory.Delete(link); }
                    check("Links: apagar a junção não apaga o alvo", Directory.Exists(target));
                }
                else check("Links: junção de teste criada", false);
                var real = Path.Combine(tmp, "real.txt");
                File.WriteAllText(real, "x");
                var hard = Path.Combine(tmp, "hard.txt");
                if (Mklink($"/H \"{hard}\" \"{real}\"", hard))
                    check("Links: hard link recusado (e o original também, tem 2 nomes)", Throws(() => Paths.NoLink(hard, tmp)) && Throws(() => Paths.NoLink(real, tmp)));
                else check("Links: hard link de teste criado", false);
                var plain = Path.Combine(tmp, "normal.txt");
                File.WriteAllText(plain, "x");
                check("Links: ficheiro normal e ficheiro que não existe passam", !Throws(() => Paths.NoLink(plain, tmp)) && !Throws(() => Paths.NoLink(Path.Combine(tmp, "novo.txt"), tmp)));
                check("Links: Store.Save normal continua", !Throws(() => Store.Save(Path.Combine(tmp, "ok.json"), new { a = 1 })) && File.Exists(Path.Combine(tmp, "ok.json")));
            }

            // O zip do ADB não escreve através de uma junção em platform-tools nem para fora da pasta
            {
                var zip = Path.Combine(tmp, "pt.zip");
                using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
                using (var w = new StreamWriter(z.CreateEntry("platform-tools/adb.exe").Open())) w.Write("x");
                var to = Path.Combine(tmp, "dados");
                Directory.CreateDirectory(to);
                Adb.Extract(zip, to);
                check("ADB: zip normal extraído", File.Exists(Path.Combine(to, "platform-tools", "adb.exe")));
                var to2 = Path.Combine(tmp, "dados2");
                var elsewhere = Path.Combine(tmp, "outro-sitio");
                Directory.CreateDirectory(to2);
                Directory.CreateDirectory(elsewhere);
                if (Mklink($"/J \"{Path.Combine(to2, "platform-tools")}\" \"{elsewhere}\"", Path.Combine(to2, "platform-tools")))
                    check("ADB: platform-tools como junção recusado", Throws(() => Adb.Extract(zip, to2)) && !File.Exists(Path.Combine(elsewhere, "adb.exe")));
                else check("ADB: junção de teste criada", false);
                var slip = Path.Combine(tmp, "slip.zip");
                using (var z = ZipFile.Open(slip, ZipArchiveMode.Create))
                using (var w = new StreamWriter(z.CreateEntry("../fora.txt").Open())) w.Write("x");
                Throws(() => Adb.Extract(slip, to));
                check("ADB: entrada do zip para fora da pasta não sai", !File.Exists(Path.Combine(tmp, "fora.txt")));
                // Um zip trocado pelo caminho (servidor ou TLS partido): só os ficheiros do ADB saem; um settings.json ou outro qualquer não
                var trocado = Path.Combine(tmp, "trocado.zip");
                using (var z = ZipFile.Open(trocado, ZipArchiveMode.Create))
                {
                    using (var w = new StreamWriter(z.CreateEntry("settings.json").Open())) w.Write("{\"Mode\":\"home\"}");
                    using (var w = new StreamWriter(z.CreateEntry("platform-tools/fastboot.exe").Open())) w.Write("x");
                    using (var w = new StreamWriter(z.CreateEntry("platform-tools/AdbWinApi.dll").Open())) w.Write("y");
                }
                var to3 = Path.Combine(tmp, "dados-zip-trocado");
                Directory.CreateDirectory(to3);
                Adb.Extract(trocado, to3);
                check("ADB: do zip só saem adb.exe e as duas DLL, nada mais no SRT_Dados", !File.Exists(Path.Combine(to3, "settings.json"))
                    && !File.Exists(Path.Combine(to3, "platform-tools", "fastboot.exe")) && File.Exists(Path.Combine(to3, "platform-tools", "AdbWinApi.dll"))
                    && Adb.TakenFromZip("platform-tools/adb.exe") && !Adb.TakenFromZip("platform-tools/../settings.json") && !Adb.TakenFromZip("adb.exe"));
                check("ADB: um ficheiro acima do teto é recusado", Adb.MaxAdbFile == 64L * 1024 * 1024
                    && File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "Phone", "Adb.cs")).Contains("if (got > MaxAdbFile) throw new IOException("));
            }

            // O signatário do ADB é lido campo a campo (O=Google LLC e C=US), não por texto
            {
                bool G(string dn) => Adb.IsGoogleSubject(new System.Security.Cryptography.X509Certificates.X500DistinguishedName(dn));
                check("ADB: o nome real do certificado da Google passa", G("CN=Google LLC, O=Google LLC, L=Mountain View, S=California, C=US, SERIALNUMBER=3582691"));
                var quoted = new System.Security.Cryptography.X509Certificates.X500DistinguishedName("CN=Evil, OU=\"a, O=Google LLC, b\", O=Evil Corp, C=US");
                check("ADB: o texto antigo aceitava um OU entre aspas com O=Google LLC", System.Text.RegularExpressions.Regex.IsMatch(quoted.Name, @"(^|,\s*)O=Google LLC(,|$)"), quoted.Name);
                check("ADB: esse OU entre aspas já não passa", !Adb.IsGoogleSubject(quoted));
                check("ADB: dois O, O parecido, minúsculas, sem país ou outro país não passam",
                    !G("O=Google LLC, O=Evil, C=US") && !G("O=Google LLC Evil, C=US") && !G("O=google llc, C=US") && !G("CN=Google LLC, O=Google LLC") && !G("O=Google LLC, C=PT"));
                check("ADB: RDN com vários valores não passa", !G("CN=x+O=Google LLC, C=US"));
                check("ADB: sem O, O com espaço no fim e país em minúsculas não passam", !G("CN=Google LLC, C=US") && !G("O=\"Google LLC \", C=US") && !G("O=Google LLC, C=us"));
                var adb = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CS2IPChanger", "adb", "adb.exe");
                if (File.Exists(adb)) check("ADB: o adb.exe instalado continua aceite", Adb.IsGoogleSigned(adb));
                check("ADB: um ficheiro sem assinatura não passa", !Adb.IsGoogleSigned(Path.Combine(tmp, "normal.txt")));
            }

            // O owned.json só manda apagar rotas com a forma das da app
            {
                var st = new Guard.OwnedState
                {
                    Routes = new() { "203.0.113.37/32|17|192.168.42.129", "0.0.0.0/1|17|192.168.42.129", "155.133.224.0/19|17|192.168.42.129",
                        "0.0.0.0/0|5|192.168.1.1", "10.0.0.0/8|5|192.168.1.1", "203.0.113.37/32|0|192.168.42.129", "203.0.113.37/32|-3|192.168.42.129",
                        "203.0.113.37/32|17|fe80::1", "203.0.113.037/32|17|192.168.42.129", "203.0.113.37/32|17", "lixo", null },
                    MetricIf = -7,
                };
                var t = Guard.Trusted(st, out var dropped);
                check("owned.json: só /32, metades do PC e blocos da Valve", t.Routes.SequenceEqual(new[] { "203.0.113.37/32|17|192.168.42.129", "0.0.0.0/1|17|192.168.42.129", "155.133.224.0/19|17|192.168.42.129" }),
                    string.Join(" ; ", t.Routes));
                check("owned.json: entradas estranhas contadas e métrica inválida largada", dropped >= 8 && t.MetricIf == -1, $"{dropped} · {t.MetricIf}");
                check("owned.json: métrica num índice real fica", Guard.Trusted(new Guard.OwnedState { MetricIf = 17 }, out _).MetricIf == 17);
            }

            // O ipwho.is nunca é perguntado pela ligação de casa sobre o IP do telemóvel
            {
                check("ipwho.is: sem ligação indicada, nada é perguntado", Net.Lookup("203.0.113.99", -1).GetAwaiter().GetResult() == null);
                check("ipwho.is: por uma placa que o Windows não usaria, nada é perguntado", Net.Lookup("203.0.113.98", 999_999).GetAwaiter().GetResult() == null);
                check("País do trace: PT é Portugal", Net.CountryOf("PT") == "Portugal", Net.CountryOf("PT"));
                check("País do trace: XX, T1, minúsculas e lixo não são país", Net.CountryOf("XX") == null && Net.CountryOf("T1") == null && Net.CountryOf("pt") == null && Net.CountryOf("PT; x") == null);
            }
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }
}
