#nullable enable
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Quem vem da 1.1.1 pela atualização automática. tests/Dados111 é o SRT_Dados de uma 1.1.1 com tudo usado (contas, servidores,
// presets de regiões, jogadores marcados, configs, modelos de perfil, estatísticas ligadas, Hide usernames, proteção ligada em
// Whole PC ao arrancar, Profiles desligado), escrito pelas classes e pelo Store.Save da própria tag v1.1.1. Só IPs de documentação e
// SteamIDs inventados. Esta versão lê esses ficheiros: nada se perde, as definições novas têm o valor certo, as páginas que a pessoa
// tinha continuam à vista e a proteção arranca como estava.
static class Atualizacao111Tests
{
    public static string Dados => Path.Combine(SecurityTests.Repo(), "tests", "Dados111");

    public delegate void Chk(string name, bool ok, string detail = "");

    public static void Run(Action<string, bool, string> report)
    {
        Chk check = (n, ok, d) => report(n, ok, d);
        NadaSePerde(check);
        DefinicoesNovas(check);
        Paginas(check);
        Protecao(check);
        Estatisticas(check);
        MudancaDePasta(check);
        SinoVazio(check);
        ReleaseQueA111Le(check);
    }

    // ------------------------------------------------------------ A release que a 1.1.1 lê

    /// <summary>
    /// A 1.1.1 instalada não muda: o que ela lê de uma release nova tem de continuar como ela o espera. O Worker responde só stable e
    /// test (outro campo e ela vai ao GitHub), a release leva Pickroute.exe com o .sha256 numa linha com esse nome, e a assinatura é da
    /// mensagem "CS2IPChanger &lt;versão&gt;\n" seguida do .sha256, com a mesma chave pública.
    /// </summary>
    static void ReleaseQueA111Le(Chk check)
    {
        string Repo(params string[] p) => File.ReadAllText(Path.Combine([SecurityTests.Repo(), .. p]));
        var latest = Repo("worker", "stats", "src", "latest.js");
        check("Release para a 1.1.1: o /v1/latest do Worker responde só { stable, test }",
            latest.Contains("? { stable: v.stable, test: v.test } : null") && latest.Contains("return new Response(JSON.stringify(tags), { headers: { 'content-type': 'application/json'"));
        var yml = Repo(".github", "workflows", "release.yml");
        check("Release para a 1.1.1: o release.yml escreve o .sha256 numa linha com o nome Pickroute.exe (o que ela procura)",
            yml.Contains("\"$hash  Pickroute.exe`n\"") && yml.Contains("$files = 'out/Pickroute.exe', 'out/Pickroute.exe.sha256'"));
        check("Release para a 1.1.1: a assinatura do release-key.mjs é a mensagem que ela verifica",
            Repo("tools", "release-key.mjs").Contains("Buffer.from(`CS2IPChanger ${version.replace(/^v/i, '')}\\n`, 'utf8'), shaFile"));
        check("Release para a 1.1.1: a chave pública é a mesma que a 1.1.1 tem",
            Updater.PublicKey == "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEGVDBUmOYb99HSTc1SZ7HxbGL+shYoH+D+eWTwW0JZ/7PfNRsMX5/65Vb/W9NDigFoaZmjhnnTriQcf9ZnjYK1A==");
    }

    // ------------------------------------------------------------ Nada se perde

    /// <summary>Cada ficheiro da 1.1.1 lido por esta versão e gravado outra vez: cada valor que lá estava continua igual, no mesmo sítio.</summary>
    static void NadaSePerde(Chk check)
    {
        RoundTrip<Settings>(check, "settings.json", s => Store.FillLists(s)!);
        RoundTrip<List<ServerItem>>(check, "servers.json");
        RoundTrip<List<PlayerFlag>>(check, "flags.json");
        RoundTrip<Dictionary<string, AccountMeta>>(check, "accounts.json");
        RoundTrip<CfgState>(check, Path.Combine("configs", "state.json"));
        RoundTrip<List<ProfileTemplate>>(check, Path.Combine("profiles", "templates.json"));
        RoundTrip<List<string>>(check, Path.Combine("profiles", "known.json"));
        RoundTrip<Guard.OwnedState>(check, "owned.json");
        // a classe das estatísticas é privada: o mesmo caminho por reflexão
        var state = typeof(Telemetry).GetNestedType("State", BindingFlags.NonPublic)!;
        typeof(Atualizacao111Tests).GetMethod(nameof(RoundTrip), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(state)
            .Invoke(null, [check, "telemetry.json", null]);

        // Cada ficheiro da pasta é lido por algum teste acima ou é texto que a app lê como está
        var lidos = new[] { "settings.json", "servers.json", "flags.json", "accounts.json", @"configs\state.json", @"profiles\templates.json",
            @"profiles\known.json", "owned.json", "telemetry.json", "launch-options", "registo.log" };
        var todos = Directory.GetFiles(Dados, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Dados, f)).ToList();
        check("1.1.1: cada ficheiro da pasta de exemplo é conferido", todos.All(lidos.Contains) && todos.Count == lidos.Length, string.Join(", ", todos.Except(lidos)));
    }

    static void RoundTrip<T>(Chk check, string rel, Func<T, T>? after = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "srt-111-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var src = Path.Combine(Dados, rel);
            var copy = Path.Combine(dir, Path.GetFileName(rel));
            File.Copy(src, copy);
            var fallback = Expression.Lambda<Func<T>>(Expression.Default(typeof(T))).Compile();
            var v = Store.Load(copy, fallback);
            if (after != null && v != null) v = after(v);
            var again = Path.Combine(dir, "again.json");
            Store.Save(again, v);
            var lost = new List<string>();
            Compare(JsonNode.Parse(File.ReadAllText(src)), JsonNode.Parse(File.ReadAllText(again)), "", lost);
            check($"1.1.1: {rel.Replace('\\', '/')} lido e gravado por esta versão sem perder nada", v != null && lost.Count == 0, string.Join(" | ", lost.Take(8)));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>Cada valor de <paramref name="before"/> está em <paramref name="after"/> no mesmo caminho e igual (o resto pode ser novo).</summary>
    static void Compare(JsonNode? before, JsonNode? after, string path, List<string> lost)
    {
        switch (before)
        {
            case JsonObject o:
                if (after is not JsonObject ao) { lost.Add(path + " deixou de ser um objeto"); return; }
                foreach (var (k, v) in o)
                {
                    // a 1.1.1 grava os nomes como estão; esta lê-os sem olhar a maiúsculas e grava-os como os tem
                    var hit = ao.FirstOrDefault(x => string.Equals(x.Key, k, StringComparison.OrdinalIgnoreCase));
                    if (hit.Key == null) { lost.Add($"{path}/{k} desapareceu"); continue; }
                    Compare(v, hit.Value, $"{path}/{k}", lost);
                }
                break;
            case JsonArray a:
                if (after is not JsonArray aa || aa.Count != a.Count) { lost.Add($"{path} tinha {a.Count} e tem {(after as JsonArray)?.Count.ToString() ?? "outra coisa"}"); return; }
                for (var i = 0; i < a.Count; i++) Compare(a[i], aa[i], $"{path}[{i}]", lost);
                break;
            default:
                if (before?.ToJsonString() != after?.ToJsonString()) lost.Add($"{path}: {before?.ToJsonString()} passou a {after?.ToJsonString() ?? "nada"}");
                break;
        }
    }

    static Settings Load111() => Store.FillLists(Store.Load(Path.Combine(Dados, "settings.json"), () => new Settings()))!;

    // ------------------------------------------------------------ As definições novas

    /// <summary>
    /// Cada definição que a 1.1.1 não tinha, com o valor que quem vem dela recebe e porquê. Uma definição nova sem linha aqui faz falhar
    /// o teste: quem a junta diz que valor tem para quem já tinha a app (nada parte entre versões).
    /// </summary>
    static readonly (string Name, object? Value, string Why)[] Novas =
    [
        ("PinnedPages", null, "null: as fixadas de origem (Connection, Regions, Accounts)"),
        ("SideMode", SideMode.Automatic, "a barra lateral como a largura da janela pede"),
        ("NavFolded", null, "nenhum grupo dobrado"),
        ("NavTilesOpen", null, "os grupos dos mosaicos fechados"),
        ("SteamGamesNoticeSeen", false, "o aviso do Idle e Achievements ainda não foi visto"),
        ("StatsAskAgain", false, "só o Install por cima de uma cópia antiga o põe"),
        ("DiscordPresence", false, "nada fala com o Discord sem a pessoa o ligar"),
        ("DiscordShowProtection", false, "de antes da página Discord; nunca no ecrã"),
        ("DiscordLook", new DiscordLook(), "as linhas da Pickroute, como vêm"),
        ("DiscordProfiles", new List<DiscordProfile>(), "nenhuma aparência do Discord guardada"),
        ("GameStateOn", true, "o GSI do CS2 ligado, como numa instalação nova (Settings > Integrations desliga e tira o cfg)"),
        ("DropReminders", false, "lembrete das drops semanais só se a pessoa o pedir"),
        ("ProjectNews", true, "notícias do projeto, uma por semana no máximo; as de segurança aparecem sempre"),
        ("DataUpdates", true, "Data updates ligados: dados assinados para esta versão, uma vez por dia com a procura de atualizações"),
        ("SystemUndone", false, "Undo system changes nunca foi usado"),
        ("SettingsSection", null, "Settings abre em General"),
        ("LastProjectConfigFetch", null, "a config do projeto nunca foi lida do GitHub"),
        ("PartSteamGames", false, "Idle e Achievements desligados, também para quem já tinha a app"),
        ("SafeSeen", false, "a página How Pickroute works nunca foi vista; quem atualiza não a recebe (SafeDue só com as portas por mostrar)"),
        ("DropsShown", true, "as drops semanais à vista em Accounts, como numa instalação nova"),
        ("LastBackupAt", null, "nenhuma cópia feita nesta versão"),
        ("LastBackupFile", null, "nenhuma cópia feita nesta versão"),
        ("WhatsNewSeen", null, "o What's new ainda não foi visto: quem atualiza da 1.1.1 vê-o uma vez"),
        ("PartsChosen", false, "as partes não foram escolhidas no instalador: as portas perguntam como antes"),
        ("PartCleanup", null, "null: a Steam cleanup segue Accounts, a parte onde estava"),
        ("PartAchievements", null, "null: Achievements segue o Idle (PartSteamGames), a parte onde estava"),
        ("PartCrosshairs", null, "null: Crosshairs ligado, como sempre esteve à vista"),
        ("PartDiscord", null, "null: Discord ligado, como sempre esteve à vista (o Rich Presence continua desligado)"),
        ("Automations", new List<AutoSetup>(), "nenhuma automação ligada: as três vêm desligadas"),
        ("WindowsNotices", true, "avisos do Windows com a app na área de notificação, como antes"),
        ("NoticeKeepDays", 14, "o sino guarda 14 dias, como numa instalação nova"),
        ("AutoBackup", false, "cópia automática semanal desligada de origem"),
        ("LastAutoBackupAt", null, "nenhuma cópia automática feita"),
        ("DataNearMonth", null, "o aviso dos 80 % do plano de dados ainda não foi mostrado"),
        ("DataResetDay", 1, "o plano de dados renova no dia 1, o mês do calendário, como a contagem da 1.1.1"),
        ("XhApplyTo", null, "nenhuma escolha guardada no Apply to accounts das miras: abre só com a conta em uso marcada"),
        ("ConfigProOnNew", false, "as contas novas não recebem o aspeto de um pro sem o ligar"),
        ("ConfigProPick", "random", "quando ligado, um pro ao acaso"),
        ("ConfigOwnLook", new Dictionary<string, string>(), "nenhuma conta com o aspeto de um pro"),
        ("XhProFavourites", new List<string>(), "nenhum pro com estrela"),
        ("Cs2LaunchOptionsNewAccount", true, "uma conta nova recebe as launch options logo (a Steam reinicia uma vez), como numa instalação nova"),
        ("LastWindow", null, "nenhum sítio guardado: a janela abre ao centro como na 1.1.1 até ser mexida"),
        ("PhoneSetupPath", null, "nenhuma maneira escolhida: o Phone setup segue o que já estava feito (ADB, hotspot, tethering) ou mostra as três"),
        ("AdbOffers", 0, "o controlo automático ainda não foi oferecido depois de ligar à mão"),
        ("AdbNoThanks", false, "ninguém disse No thanks à oferta do controlo automático"),
        ("OldFolderAsked", false, "a pasta antiga ainda não foi perguntada: pergunta uma vez se só ficou pelo SRT_Dados"),
        ("LastHomeIpAt", null, "o IP de casa guardado não tem data: sem rede de casa não confirma os dados móveis até ser medido outra vez"),
        ("FirstOpenPending", false, "quem atualiza nunca conta como primeira abertura (GET /v1/first só numa instalação nova)"),
        ("UpdateTold", null, "nenhuma versão dita ainda: a próxima avisa uma vez"),
        ("UpdateToldByWindows", null, "nem numa notificação do Windows"),
        ("LastDailyCheck", null, "nenhuma diária guardada: a próxima conta 24 h depois da última procura (LastUpdateCheck), como antes"),
        ("UpdateInstall", UpdateInstall.NotAsked, "as versões novas esperam pelo clique, como antes, até a pessoa escolher (a pergunta única)"),
        ("UpdatedToSay", null, "nenhuma versão se instalou sozinha: nada por dizer"),
        ("PlayIn", null, "não está a jogar num lugar (Regions > Play in): nada para voltar atrás"),
        ("Cs2RatedPops", null, "os pops da última tabela do CS2 por saber: o Play in conta todos até ler uma"),
    ];

    /// <summary>
    /// Os nomes que o Settings da 1.1.1 grava em settings.json, tirados da build da tag v1.1.1 (as propriedades com set e sem
    /// JsonIgnore). Um valor nulo não é gravado, por isso o ficheiro de exemplo não os tem a todos.
    /// </summary>
    static readonly string[] Nomes111 =
    [
        "AccountSort", "AccountsView", "AutoJoinFollowed", "AutoModeByQuality", "AutoQuery", "AutoStreamer", "BlockedRegions", "ChangeMethod",
        "CheckUpdates", "ChecksShowAll", "CleanupOnExit", "CloseAsked", "CloseToTray", "CommandSounds", "ConfigCategories", "ConfigMainId",
        "ConfigMode", "ConfigOnLogin", "ConfigOnNewAccount", "ConfigOptOut", "CountUpdateCheck", "Cs2LaunchOptions", "Cs2Path", "DataMonth",
        "DataMonthBytes", "DataWarnGb", "DataWarnedMonth", "DeadlockRegions", "DefaultPort", "DotaRegions", "EgressAdapterId", "EgressSsid",
        "GameMode", "HotkeyRejoin", "HotkeySwitch", "IpHistory", "KeepPcOffPhone", "Language", "LastGithubCheck", "LastHomeIp",
        "LastHomeIpFromHome", "LastServer", "LastServerAt", "LastUpdateCheck", "LaunchCs2", "LegacyCleaned", "LockCs2", "MaxAttempts", "Mode",
        "OffSeconds", "OpenWithCs2", "PartAccounts", "PartConfigs", "PartPhone", "PartProfiles", "PhoneIsIphone", "PhoneSeen",
        "ProfileAutoTemplateId", "ProfileTemplateId", "ProtectOnStart", "RegionPresetOnStart", "RegionPresets", "RegionsKeep", "RegionsMaxPing",
        "RegionsPitchSeen", "RegionsRevision", "RequireGoodLink", "RequireNew16", "RulesRenamedPickroute", "StartDoor", "StatsAccepted",
        "StatsNotice", "StatsOff", "SteamApiKey", "SteamApiKeySealed", "SteamOffline", "SteamOnEgress", "SteamSilent", "StreamerMode",
        "SwitchAccount", "SwitchIp", "SwitchOpenWith", "SwitchRejoin", "TestVersions", "TourSeen", "TrayHinted", "UpdateLatest",
        "UpdateLatestTest", "UseWithProtectionOff", "WholePcBeforeWeak",
    ];

    static void DefinicoesNovas(Chk check)
    {
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(Dados, "settings.json")))!.AsObject();
        check("1.1.1: o settings.json de exemplo só tem nomes que a 1.1.1 grava", json.All(p => Nomes111.Contains(p.Key)), string.Join(", ", json.Select(p => p.Key).Except(Nomes111)));
        var had = Nomes111.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // os que a 1.1.1 grava e esta já não lê: perdiam-se
        var props = typeof(Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() == null).ToList();
        // a chave da API da Steam: a 1.1.1 grava-a cifrada só quando há uma, e nunca neste exemplo
        var all = props.Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name).ToList();
        var gone = Nomes111.Where(n => !all.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
        check("1.1.1: cada definição que a 1.1.1 grava ainda é lida por esta versão", gone.Count == 0, string.Join(", ", gone));
        // only what the public source declares: the development build adds settings of its own that a release never has
        var publico = string.Join("\n", Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Replace('\\', '/').Contains("/src/Privado/")).Select(File.ReadAllText));
        var names = all.Where(n => n is not ("SteamApiKeySealed" or "SteamApiKey") && Regex.IsMatch(publico, $@"\b{n}\s*\{{\s*get")).ToList();
        var novas = names.Where(n => !had.Contains(n)).ToList();
        var semLinha = novas.Where(n => Novas.All(x => x.Name != n)).ToList();
        check("1.1.1: cada definição nova tem o valor que quem vem da 1.1.1 recebe (tabela Novas)", semLinha.Count == 0, string.Join(", ", semLinha));
        var aMais = Novas.Where(x => !novas.Contains(x.Name)).Select(x => x.Name).ToList();
        check("1.1.1: a tabela Novas só tem definições que a 1.1.1 não tinha e esta tem", aMais.Count == 0, string.Join(", ", aMais));

        var s = Load111();
        foreach (var (name, value, why) in Novas)
        {
            var p = typeof(Settings).GetProperty(name);
            if (p == null) continue;
            var got = System.Text.Json.JsonSerializer.Serialize(p.GetValue(s));
            var want = System.Text.Json.JsonSerializer.Serialize(value);
            check($"1.1.1: {name} vem como {want} ({why})", got == want, got);
        }
    }

    // ------------------------------------------------------------ As páginas

    static readonly string[] Paginas111 = ["Connection", "Servers", "Regions", "Accounts", "Configs", "Profiles", "Log", "Settings"];

    static void Paginas(Chk check)
    {
        var s = Load111();
        var parts = s.Parts;
        bool On(PageEntry p) => p.Group == NavGroup.Bottom || MainWindow.NavShown(parts, p.Id);
        var shown = PageRegistry.Shown(On).Select(p => p.Id).ToHashSet();
        // A 1.1.1 mostrava cada página com a sua parte ligada (Profiles desligado neste exemplo)
        var tinha = Paginas111.Where(id => id != "Profiles").ToList();
        check("1.1.1: cada página que a pessoa tinha à vista continua na barra lateral", tinha.All(shown.Contains), string.Join(", ", tinha.Where(id => !shown.Contains(id))));
        check("1.1.1: uma página que a pessoa tinha escondida (Profiles desligado) continua escondida", !shown.Contains("Profiles"));
        check("1.1.1: Idle e Achievements não aparecem a quem vem da 1.1.1", !shown.Contains("Idle") && !shown.Contains("Achievements"));
        var pinned = PageRegistry.PinnedShown(s.PinnedPages, On).Select(p => p.Id).ToList();
        check("1.1.1: as fixadas de origem estão à vista (Connection, Regions, Accounts)", pinned.SequenceEqual(["Connection", "Regions", "Accounts"]), string.Join(",", pinned));
        check("1.1.1: nenhum grupo da lista abre dobrado", s.NavFolded == null || s.NavFolded.Count == 0);
        check("1.1.1: a janela abre na Connection, como na 1.1.1 com o telemóvel já visto (sem as portas do primeiro arranque)",
            !MainWindow.StartOnRegions(s.PhoneSeen, s.StartDoor, false) && MainWindow.NavShown(parts, "Connection")
            && !MainWindow.DoorsDue(s.TourSeen, s.PhoneSeen, false, false));
    }

    // ------------------------------------------------------------ A proteção

    static void Protecao(Chk check)
    {
        var s = Load111();
        // A 1.1.1 arranca a nova com "--updated --on" ou "--updated --off" (AppIds.Args.ForUpdate dela, escrito aqui como ela o escreve)
        string[] on = ["--updated", "--on"], off = ["--updated", "--off"];
        check("1.1.1: os argumentos que a 1.1.1 passa à versão nova são os que esta lê",
            AppIds.Args.Updated == "--updated" && AppIds.Args.On == "--on" && AppIds.Args.Off == "--off");
        check("1.1.1: atualizada com a proteção ligada, arranca ligada", Guard.OnAtStart(true, on, s.ProtectOnStart, false, false, s.NoPhone) && App.ProtectionLeftOn(on));
        check("1.1.1: atualizada com a proteção desligada, arranca desligada (mesmo com Turn on at start)",
            !Guard.OnAtStart(true, off, s.ProtectOnStart, false, false, s.NoPhone) && !App.ProtectionLeftOn(off));
        check("1.1.1: no arranque seguinte, Turn on protection at start continua a ligá-la", Guard.OnAtStart(false, [], s.ProtectOnStart, false, false, s.NoPhone));
        check("1.1.1: o modo continua Whole PC", Guard.ModeFor(s.Mode, s.GameMode, false) == "all");
        // As regiões que a pessoa desligou na 1.1.1 (os ids que a 1.1.1 faz da lista da Valve) continuam a ser regiões desta e continuam bloqueadas
        var cfg = Regions.Parse(File.ReadAllText(Path.Combine(SecurityTests.Repo(), "tests", "fixtures", "sdrconfig.json")), DateTime.UtcNow);
        var regions = Regions.Group(cfg);
        var unknown = s.BlockedRegions.Concat(s.RegionPresets.SelectMany(p => p.Blocked)).Where(id => regions.All(r => r.Id != id)).Distinct().ToList();
        check("1.1.1: as regiões desligadas e as dos presets ainda existem com o mesmo id", unknown.Count == 0, string.Join(", ", unknown));
        check("1.1.1: as regiões desligadas continuam bloqueadas (IPs dos relays na regra)",
            Regions.BlockedIps(regions, s.BlockedRegions).Count > 0 && s.BlockedRegions.All(id => Regions.BlockedIps(regions, [id]).Count > 0));
        var owned = Guard.Trusted(Store.Load(Path.Combine(Dados, "owned.json"), () => new Guard.OwnedState()), out var dropped);
        check("1.1.1: as rotas que a 1.1.1 pôs no Windows são lidas (para as tirar ou manter), nenhuma posta de parte",
            owned.Routes.Count == 5 && dropped == 0 && owned.MetricIf == 17, $"{owned.Routes.Count} rotas, {dropped} postas de parte");
    }

    // ------------------------------------------------------------ Estatísticas e atualizações

    static void Estatisticas(Chk check)
    {
        var file = Path.Combine(Dados, "settings.json");
        var asked = false;
        var gate = App.StatsGate([AppIds.Args.Updated, AppIds.Args.On], () => { asked = true; return true; }, file);
        check("1.1.1: o aviso das estatísticas não volta a aparecer a quem já o aceitou", !asked && gate.Go && !gate.JustAccepted && App.StatsAcceptedIn(file));
        var s = Load111();
        check("1.1.1: as estatísticas continuam ligadas e a contagem da verificação de atualizações também",
            s.StatsAccepted && !s.StatsOff && s.CountUpdateCheck == true && s.CheckUpdates);
        check("1.1.1: Hide usernames continua ligado", s.StreamerMode);

        // Os valores escritos pela 1.1.1 continuam a querer dizer o mesmo
        check("1.1.1: a língua (pt-BR) continua a ser uma das da app", Loc.Codes.Contains(s.Language), s.Language ?? "");
        check("1.1.1: as teclas de atalho gravadas continuam a ser lidas",
            Hotkey.TryParse(s.HotkeySwitch, out _, out _) && Hotkey.TryParse(s.HotkeyRejoin, out _, out _), $"{s.HotkeySwitch} / {s.HotkeyRejoin}");
        check("1.1.1: o modo da sincronização de configs continua a existir", CfgMode.All.Contains(s.ConfigMode), s.ConfigMode ?? "");
        var phone = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Phone.cs"));
        check("1.1.1: Change IP pelo modo de avião (\"airplane\") continua a existir", s.ChangeMethod == "airplane" && phone.Contains("_s.ChangeMethod == \"airplane\" ? Adb.Method.Airplane"));
        var acc = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Accounts.cs"));
        check("1.1.1: a ordem das contas (ready) e a vista em linhas continuam a existir",
            acc.Contains("\"ready\" =>") && MainWindow.ShowRows(1, s.AccountsView) && MainWindow.AccViewIndex(s.AccountsView) == 1, s.AccountsView ?? "");
    }

    // ------------------------------------------------------------ A mudança de Program Files\CS2 IP Changer para Program Files\Pickroute

    /// <summary>
    /// A 1.1.1 instalada (CS2IPChanger.exe em Program Files\CS2 IP Changer) põe a versão nova no lugar do seu exe; esta arranca de lá e
    /// leva-se a si e ao SRT_Dados para Program Files\Pickroute. Cada ficheiro do SRT_Dados chega igual, byte a byte.
    /// </summary>
    static void MudancaDePasta(Chk check)
    {
        var root = Path.Combine(Path.GetTempPath(), "srt-111m-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var p = new Relocate.Places(Path.Combine(root, "Program Files", AppIds.LegacyDisplayName), Path.Combine(root, "Program Files", AppIds.InstallFolder),
                Path.Combine(root, "ProgramData", AppIds.LegacyName), Path.Combine(root, "ProgramData", AppIds.Name));
            var oldData = Path.Combine(p.OldDir, AppIds.DataFolder);
            foreach (var f in Directory.GetFiles(Dados, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(oldData, Path.GetRelativePath(Dados, f));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(f, to);
            }
            var exe = Path.Combine(p.OldDir, AppIds.LegacyExeName);
            File.WriteAllBytes(exe, Enumerable.Range(0, 50_000).Select(i => (byte)(i * 13)).ToArray());
            File.WriteAllText(exe + AppIds.OldSuffix, "a 1.1.1 que se atualizou");
            Relocate.Moved m;
            using (var self = File.OpenRead(exe)) m = Relocate.Move(self, "1.2.0", p, d => Paths.IsLink(d));
            var newData = Path.Combine(p.NewDir, AppIds.DataFolder);
            var diff = Directory.GetFiles(Dados, "*", SearchOption.AllDirectories)
                .Where(f => { var to = Path.Combine(newData, Path.GetRelativePath(Dados, f)); return !File.Exists(to) || !File.ReadAllBytes(to).SequenceEqual(File.ReadAllBytes(f)); })
                .Select(f => Path.GetRelativePath(Dados, f)).ToList();
            check("1.1.1 instalada: o SRT_Dados inteiro chega a Program Files\\Pickroute igual, byte a byte", diff.Count == 0 && File.Exists(m.Exe), string.Join(", ", diff));
            check("1.1.1 instalada: o SRT_Dados sai da pasta antiga (não há dois)", !Directory.Exists(oldData));
            check("1.1.1 instalada: as definições lidas da pasta nova são as da 1.1.1",
                Store.Load(Path.Combine(newData, "settings.json"), () => new Settings()) is { Mode: "all", ProtectOnStart: true, StreamerMode: true, Language: "pt-BR" });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // ------------------------------------------------------------ O sino

    static void SinoVazio(Chk check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "srt-111s-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var c = new NoticeCenter(Path.Combine(dir, NoticeCenter.FileName));
            check("1.1.1: o sino começa vazio (a 1.1.1 não tinha notices.json)", c.Items.Count == 0 && c.Unread == 0);
            check("1.1.1: nada no SRT_Dados da 1.1.1 se chama notices.json", !File.Exists(Path.Combine(Dados, NoticeCenter.FileName)));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
