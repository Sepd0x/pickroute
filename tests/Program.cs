using System.IO;
using SRT.Core;

// "--steam-app <jogo> <pipe> --fake <modo>": o runner faz de helper da Steam nos testes do Idle e Achievements (IdleConquistasTests.cs)
if (SteamHelper.IsHelper(args)) return SteamHelper.Run(args);
// "--steam-local games|idle|ach|set|undo": o motor com a Steam a sério deste PC, sem janela (guião manual do Idle e Achievements)
if (args.Length > 0 && args[0] == "--steam-local") return await IdleConquistasTests.Cli(args);
// "--admin <ficheiro>": testes que precisam de admin (só regras e rotas de teste), ver AdminTests.cs
if (args.Length > 1 && args[0] == "--admin") Environment.Exit(await AdminTests.Run(args[1]));
// "--dll-search <nome>": processo à parte do teste da pesquisa de DLLs (SecurityTests.cs)
if (args.Length > 1 && args[0] == "--dll-search") return SecurityTests.DllSearchChild(args[1]);
// "--cultura <nome>": processo à parte com o formato regional do Windows trocado desde o arranque (CulturaTests.cs)
if (args.Length > 1 && args[0] == "--cultura") return CulturaTests.Child(args[1]);
// "--ui-smoke": o smoke test da UI a sério (tools/ui-smoke.ps1, abre a build Debug sem UAC); "--ui-smoke --proof": a prova dele
if (args is ["--ui-smoke"] or ["--ui-smoke", "--proof"]) return UiSmokeTests.Smoke(args.Length > 1);
// "--ler-automacao <ficheiro>": lê um texto colado como o Paste automation (servidores, presets e etiquetas de exemplo) e diz o que deu
if (args is ["--ler-automacao", var lido]) return AutomacoesTextoTests.LerFicheiro(lido);
// "--orcamento [exe] [--guardar | --guardar-antes]": o orçamento de desempenho a sério, 3 arranques do demo (OrcamentoDesempenhoTests.cs)
if (args.Length > 0 && args[0] == "--orcamento") return OrcamentoDesempenhoTests.Medir(args);

// "--a2s <ip> <porta> <ip local>": pergunta a um servidor real (pelo telemóvel) e mostra os jogadores
if (args.Length > 3 && args[0] == "--a2s")
{
    var info = await A2S.Query(args[1], int.Parse(args[2]), args[3], 3000);
    Console.WriteLine($"{info.Name} · {info.Map} · {info.Players}/{info.MaxPlayers} · bots {info.Bots} · {info.PingMs} ms · lista {(info.PlayerList == null ? "nula" : info.PlayerList.Count.ToString())}");
    foreach (var pl in info.PlayerList ?? new()) Console.WriteLine($"  {pl.Name} · {pl.Score} · {pl.Time}");
    return 0;
}

// "--qualidade-real [appid]": o Test the connection da Regions a sério, deste PC (lista da Valve, ICMP pelo IP local da rota por
// defeito, 20 ecos por região, 8 de cada vez). Só lê: não mexe na Firewall nem nas rotas.
if (args.Length > 0 && args[0] == "--qualidade-real")
{
    var game = RegionGames.All.FirstOrDefault(g => args.Length > 1 && g.AppId.ToString() == args[1]) ?? RegionGames.Cs2;
    var cfg = await Regions.Load(Path.Combine(Path.GetTempPath(), "pickroute-qualidade-sdr.json"), game: game);
    if (cfg == null) { Console.WriteLine("sem a lista da Valve"); return 1; }
    string local;
    using (var u = new System.Net.Sockets.UdpClient()) { u.Connect("1.1.1.1", 53); local = ((System.Net.IPEndPoint)u.Client.LocalEndPoint!).Address.ToString(); }
    var regions = Regions.Group(cfg);
    Console.WriteLine($"{game.Name}: {regions.Count} regiões, revisão {cfg.Revision}, a partir de {local}");
    var t0 = DateTime.Now;
    var res = await RegionTest.All(regions, ip => Regions.PingFrom(ip, local), CancellationToken.None);
    foreach (var r in regions.OrderBy(r => res.TryGetValue(r.Id, out var q) && !q.NoAnswer ? q.AvgMs : int.MaxValue))
        if (res.TryGetValue(r.Id, out var q)) Console.WriteLine($"  {r.City,-22} {q.Word,-10} média {q.AvgMs,4} ms  jitter {q.JitterMs,3} ms  perda {q.LossPct,3}%  ({q.Sent} ecos)");
    Console.WriteLine($"{res.Count} regiões em {(DateTime.Now - t0).TotalSeconds:0} s: {res.Values.Count(q => q.Level == QualityLevel.Good)} boas, {res.Values.Count(q => q.Level == QualityLevel.Fair)} razoáveis, {res.Values.Count(q => q.Level == QualityLevel.Bad)} fracas, {res.Values.Count(q => q.NoAnswer)} sem resposta");
    return 0;
}

// "--bufferbloat-real [MB]": o teste de bufferbloat a sério (a carga vem do Worker do projeto: sem o /v1/load publicado dá "no-load"),
// pela rota por defeito deste PC, com MB de descarga (3 por defeito) e um
// terço disso de envio, ao relay da região mais perto. Mostra também o estado da Steam sem chave e o DNS. Só lê.
if (args.Length > 0 && args[0] == "--bufferbloat-real")
{
    var mb = args.Length > 1 && int.TryParse(args[1], out var m) ? Math.Clamp(m, 1, 50) : 3;
    string local;
    using (var u = new System.Net.Sockets.UdpClient()) { u.Connect("1.1.1.1", 53); local = ((System.Net.IPEndPoint)u.Client.LocalEndPoint!).Address.ToString(); }
    var cfg = await Regions.Load(Path.Combine(Path.GetTempPath(), "pickroute-bufferbloat-sdr.json"));
    if (cfg == null) { Console.WriteLine("sem a lista da Valve"); return 1; }
    var regions = Regions.Group(cfg);
    var pings = await Regions.PingAll(regions, local);
    var relay = Bufferbloat.PickRelay(regions, pings);
    Console.WriteLine($"relay: {(relay == null ? "nenhum respondeu" : regions.First(r => r.RelayIps.Count > 0 && r.RelayIps[0] == relay).City)}");
    Console.WriteLine(Diagnosis.Relays(pings).Detail);
    var dns = new List<DnsProbe>();
    foreach (var h in Diagnosis.DnsHosts) dns.Add(await Diagnosis.Resolve(h));
    Console.WriteLine("DNS: " + Diagnosis.Dns(dns).Detail);
    using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    http.DefaultRequestHeaders.UserAgent.ParseAdd(AppIds.UserAgent);
    var web = await SteamStatus.ProbeWeb(http);
    Console.WriteLine($"Steam: {SteamStatus.Text(SteamStatus.Verdict(web, null, null, 0))} ({web.Status}, {web.Ms} ms)");
    if (relay == null) return 1;
    // sem MB: o orçamento de casa da app (BloatBudget.Home); "--bufferbloat-real 16 phone": o do telemóvel
    var budget = args.Length > 2 && args[2] == "phone" ? BloatBudget.Default : args.Length > 1 ? BloatBudget.Default with { DownBytes = mb * 1_000_000L, UpBytes = mb * 1_000_000L / 3 } : BloatBudget.Home;
    Console.WriteLine(Bufferbloat.CostText(budget, phone: false));
    var res = await Bufferbloat.Run("home", () => Regions.PingFrom(relay, local), SpeedLoad.Download(http, budget.Streams), SpeedLoad.Upload(http, budget.Streams), budget, CancellationToken.None);
    Console.WriteLine(Bufferbloat.Text(res));
    Console.WriteLine(Bufferbloat.Summary(res));
    Console.WriteLine($"repouso {res.Idle.AvgMs} ms (perda {res.Idle.LossPct}%), descarga {res.Down?.Mbps:0.0} Mbit/s em {res.Down?.Took.TotalMilliseconds:0} ms com {res.Down?.Replies.Count} ecos [{string.Join(",", res.Down?.Replies ?? Array.Empty<int>())}], envio {res.Up?.Mbps:0.0} Mbit/s em {res.Up?.Took.TotalMilliseconds:0} ms com {res.Up?.Replies.Count} ecos [{string.Join(",", res.Up?.Replies ?? Array.Empty<int>())}], gastou {res.BytesUsed / 1e6:0.0} MB, curto {res.Short}, erro {res.Error ?? "-"}");
    return 0;
}

// "--partes [n]": a suite inteira em n processos ao mesmo tempo (4 por omissão), com um só veredicto; "--parte i/n": só a parte i (Partes.cs)
if (args.Length > 0 && args[0] == "--partes") return await Partes.Lancar(args);

// Testes só de leitura: não mexem em rotas, Firewall nem no Steam deste PC.
var fails = 0;
// O que é saltado conta-se e diz-se no fim, antes do veredicto (a última linha fica "TUDO OK", que os scripts leem)
var saltos = new Saltos(Console.Out);
Console.SetOut(saltos);
void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "OK  " : "FALHA")} {name} {detail}");
    if (!ok) fails++;
}
// "--por-corrigir": só os erros ainda por corrigir, um teste por erro, que falham até à correção (ErrosPorCorrigirTests.cs); fora da corrida completa
if (args is ["--por-corrigir"]) { await ErrosPorCorrigirTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--rede-telemovel": só os da Steam pelo telemóvel depois do Change IP e da proteção ligada (SteamPeloTelemovelTests.cs) e do reset
// automático da partilha USB com um Change IP a meio (PartilhaUsbResetTests.cs) e dos dois telemóveis (DoisTelemoveisTests.cs)
if (args is ["--rede-telemovel"]) { SteamPeloTelemovelTests.Run(Check); PartilhaUsbResetTests.Run(Check); DoisTelemoveisTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--telemovel-volta": só os da gama do IP novo (GamaDoIpTests.cs), do telemóvel que sai a meio (TelemovelSaiuTests.cs) e da qualidade numa queda (QualidadeQuedaTests.cs)
if (args is ["--telemovel-volta"]) { await GamaDoIpTests.Run(Check); await TelemovelSaiuTests.Run(Check); QualidadeQuedaTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--settings-sha": só os do SHA das definições de uma config, que fica no state.json (SettingsShaTests.cs)
if (args is ["--settings-sha"]) { SettingsShaTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--configs-cortes": só os de uma cópia de configs cortada a meio (CortesConfigsTests.cs); "--configs": todos os que copiam configs do CS2
if (args is ["--configs-cortes"]) { CortesConfigsTests.Run(Check); return fails == 0 ? 0 : 1; }
if (args is ["--configs"])
{
    Paths.Ensure();
    SettingsShaTests.Run(Check); CortesConfigsTests.Run(Check); ConfigTests.Run((n, ok, d) => Check(n, ok, d), (n, ok, d) => Check(n, ok, d)); MiraProsTests.Run(Check); CrosshairsTests.Run(Check);
    ContasConfigsTests.Run(Check); ContasDesempenhoTests.Run(Check); Correcoes123DesfazerTests.Run(Check); Correcoes123AutomacoesTests.Run(Check); SnapshotsRestauroTests.Run(Check); CopiaRestauroTests.Run(Check);
    RegioesTravaoTests.Run(Check); Critico112Tests.Run(Check); RevisaoDTests.Run(Check); CenariosReaisTests.Run(Check); SegundaPassagem27Tests.Run(Check); Atualizacao111Tests.Run(Check);
    AtualizacaoPaginasTests.Run(Check); FechoLimpoTests.Run(Check); LocTests.Run(Check); RepoPublicoTests.Run(Check); PartesTests.Run(Check);
    return fails == 0 ? 0 : 1;
}
// "--cartao": só os testes do cartão para partilhar e do CS2 max ping (CartaoPartilharTests.cs); "--cartao <pasta>": as versões em PNG
if (args is ["--cartao"]) { CartaoPartilharTests.Run(Check); return fails == 0 ? 0 : 1; }
if (args is ["--cartao", var cartaoDir]) return CartaoPartilharTests.Shots(cartaoDir);
// "--chegada": só os das automations que dizem o que o CS2 fez mesmo: a consola e o menu, o limite de mudanças, a chegada ao servidor (ChegadaAutomacoesTests.cs)
if (args is ["--chegada"]) { await ChegadaAutomacoesTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--voltar-steam": só os do aviso de um crash e do "No Steam logon", com o botão que reinicia a Steam e volta ao servidor (VoltarComSteamTests.cs)
if (args is ["--voltar-steam"]) { VoltarComSteamTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--entradas": só os das entradas num servidor que ninguém pediu e das esperas que não se cancelavam (EntradasSozinhasTests.cs)
if (args is ["--entradas"]) { EntradasSozinhasTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--zona-entradas": esses e os das classes que leem ou usam o Join, as esperas e as automations de servidor
if (args is ["--zona-entradas"])
{
    EntradasSozinhasTests.Run(Check); VoltarComSteamTests.Run(Check); await ChegadaAutomacoesTests.Run(Check); Correcoes123VagaValveTests.Run(Check); await Correcoes123AutomacoesTests.Run(Check);
    Correcoes123ContasTests.Run(Check); AutomacoesServidorTests.Run(Check); AutomacoesTests.Run(Check); AutomacoesCombinadasTests.Run(Check); AutomacoesGatilhosNovosTests.Run(Check);
    AutomacoesTextoTests.Run(Check); MotivoDaVigiaTests.Run(Check); BugsLogicosTests.Run(Check); Beta9Tests.Run(Check); Beta11Tests.Run(Check);
    RevisaoCTests.Run(Check); RevisaoFTests.Run(Check); Auditoria2Tests.Run(Check); Feedback9NovTests.Run(Check); QuickActionsTests.Run(Check);
    SegundaPassagem27Tests.Run(Check); TentarMaisTardeTests.Run(Check); Untangle1106Tests.Run(Check); Uso27NovTests.Run(Check); SemProtecaoTests.Run(Check);
    await TrocaIpCaboTests.Run(Check); await FecharDuranteTrocaTests.Run(Check); RejoinOndeEstasTests.Run(Check); CenCorrecoesTests.Run(Check); SaidasCs2Tests.Run(Check);
    PerguntaSobrePerguntaTests.Run(Check); PerguntaDepoisDaEsperaTests.Run(Check); RespostaCliquesTests.Run(Check); FalhasCaladasTests.Run(Check); LocTests.Run(Check);
    RepoPublicoTests.Run(Check); PartesTests.Run(Check); DesignSyncTests.Run(Check);
    Console.WriteLine(fails == 0 ? "\nZONA ENTRADAS OK" : $"\n{fails} FALHA(S)");
    return fails;
}
// "--funcionamento": só os das funções das páginas que tinham de fazer o que dizem (FuncionamentoPaginasTests.cs)
if (args is ["--funcionamento"]) { FuncionamentoPaginasTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--partilhar": só os dos códigos para partilhar presets de regiões e miras (PartilharTests.cs)
if (args is ["--partilhar"]) { PartilharTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--marcadores": só a procura de marcadores de conflito deixados por um merge (MarcadoresConflitoTests.cs)
if (args is ["--marcadores"]) { MarcadoresConflitoTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--instalador": só os da instalação nova (InstaladorTests.cs), com a cópia de instalação a correr os passos como no PC de quem instala
if (args is ["--instalador"]) { InstaladorTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--sha-errado": só os de um exe trocado com o .sha256 assinado verdadeiro (Sha256ErradoTests.cs)
if (args is ["--sha-errado"]) { Sha256ErradoTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--bandeja-icone": só os de viver em segundo plano (BackgroundTests.cs). O do ícone precisa da barra do Windows: num ambiente à parte falha
if (args is ["--bandeja-icone"]) { BackgroundTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--sozinha": só os das travas de uma versão que se instala sem clique (AtualizarSozinhaTests.cs), com os da nova tentativa, que usa o mesmo caminho
if (args is ["--sozinha"]) { AtualizarSozinhaTests.Run(Check); PorqueEsperaTests.Run(Check); TentarMaisTardeTests.Run(Check); Sha256ErradoTests.Run(Check); SondaArranqueTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--instalador-linguas": só a escolha das atualizações, com o passo do instalador medido nas 7 línguas em dois ecrãs pequenos (AtualizacaoAutomaticaTests.cs)
if (args is ["--instalador-linguas"]) { AtualizacaoAutomaticaTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--auto-update": a atualização sozinha ou com clique (AtualizacaoAutomaticaTests.cs) e os que leem o mesmo código (Settings, instalador, línguas,
// quem vem da 1.1.1, a faixa do projeto)
if (args is ["--auto-update"])
{
    AtualizacaoAutomaticaTests.Run(Check); AtualizarSozinhaTests.Run(Check); PorqueEsperaTests.Run(Check); TentarMaisTardeTests.Run(Check); Sha256ErradoTests.Run(Check); InstaladorTests.Run(Check); UiInstaladorTests.Run(Check); TourPrimeiroCaminhoTests.Run(Check); SettingsNiveisTests.Run(Check); SettingsAtualizacoesTests.Run(Check); CanaisTests.Run(Check);
    ContagemUTests.Run(Check); Atualizacao111Tests.Run(Check); AtualizacaoPaginasTests.Run(Check); await Seguranca121Tests.Run(Check); Uso27NovTests.Run(Check); ProcuraTests.Run(Check);
    AvisoTests.Run(Check); Usabilidade2Tests.Run(Check); Correcoes123TextosPrivacidadeTests.Run(Check); await Correcoes123TextosPrivacidadeTests.RunSignal(Check); FalhaAtualizacaoTests.Run(Check);
    await ConfigRemotaTests.Run(Check); LocTests.Run(Check); RepoPublicoTests.Run(Check); PartesTests.Run(Check);
    return fails == 0 ? 0 : 1;
}
// "--fecho-limpo": só os dos avisos de crash falsos e das gravações que um crash não estraga (FechoLimpoTests.cs)
if (args is ["--fecho-limpo"]) { FechoLimpoTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--update-avisos": só os do aviso de uma versão nova (AvisoVersaoTests.cs), de fechar a app com o download a correr (FecharDuranteDownloadTests.cs)
// do exe que outro programa prende (FicheiroPresoTests.cs) e da percentagem à vista (PercentagemDownloadTests.cs)
if (args is ["--update-avisos"]) { AvisoVersaoTests.Run(Check); await FecharDuranteDownloadTests.Run(Check); FicheiroPresoTests.Run(Check); PercentagemDownloadTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--nomes-relatorio": só os dos nomes numa cópia de configs cortada, tapados no relatório, e do que o Install não copia (NomesNoRelatorioTests.cs)
if (args is ["--nomes-relatorio"]) { NomesNoRelatorioTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--cfg-juncao": a cfg do CS2 que passa a junção depois de a app a segurar (CfgJuncaoTests.cs), com os vizinhos que escrevem lá
if (args is ["--cfg-juncao"]) { CfgJuncaoTests.Run(Check); await GameStateTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--escritas": os atalhos, a limpeza da Steam e a cópia antiga não vão parar a outro sítio por uma ligação (EscritasTests.cs);
// "--escritas-vizinhos": esses e os que já havia dos atalhos, da mudança de pasta e da limpeza
if (args is ["--escritas"] or ["--escritas-vizinhos"])
{
    EscritasTests.Run(Check);
    if (args[0] == "--escritas") return fails == 0 ? 0 : 1;
    await NomeDentroTests.Run(Check);
    await PastaAntigaTests.Run(Check);
    InstalacaoAtualizacaoTests.Run(Check);
    LimpezaSteamTests.Run(Check);
    return fails == 0 ? 0 : 1;
}
// "--opcoes-sessoes": as opções de arranque do CS2 e as sessões guardadas (as duas seguram a pasta com SafeFile.Hold), e os do próprio Hold
if (args is ["--opcoes-sessoes"])
{
    Paths.Ensure();
    ErrosComSaidaTests.Run(Check);
    ConsolaBansTests.Run(Check);
    Beta11Tests.Run(Check);
    // o que depende deste PC diz-se como salto, nunca como falha (o Env só existe mais abaixo)
    await ProfileTests.Run(Check, (nome, ok, detalhe) => { if (ok) Check(nome, ok, detalhe); else Console.WriteLine($"SALTO {nome} (depende do PC) {detalhe}"); });
    AuditTests.Run(Check);
    return fails == 0 ? 0 : 1;
}
// "--camadas": só os do que pode abrir por cima de quê (CamadasTests.cs) e do sino
if (args is ["--camadas"]) { CamadasTests.Run(Check); CamadasRonda2Tests.Run(Check); SinoCopiaDropsTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--config": só a configuração do projeto (ConfigRemotaTests.cs)
if (args is ["--config"]) { await ConfigRemotaTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--data": só os Data updates (DataUpdatesTests.cs)
if (args is ["--data"]) { await DataUpdatesTests.Run(Check); await ConfigRemotaTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--atualizacao-111": só os de quem vem da 1.1.1 pela atualização automática (Atualizacao111Tests.cs, dados em tests/Dados111)
if (args is ["--atualizacao-111"]) { Atualizacao111Tests.Run(Check); await Desinstalar120Tests.Run(Check); return fails == 0 ? 0 : 1; }
// "--copia-restauro": só os da cópia e do restauro quando algo corre mal: restauro parado a meio, ficheiro que não se lê, cópia grande demais, desfazer (CopiaRestauroTests.cs)
if (args is ["--copia-restauro"]) { CopiaRestauroTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--snapshots-restauro": só os de substituir um snapshot, reiniciar depois de um restauro, desfazer listas vazias, snapshots a mais e servidores que a lista não guarda (SnapshotsRestauroTests.cs)
if (args is ["--snapshots-restauro"]) { SnapshotsRestauroTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--promessas": só os do que se promete ao público (PromessasTests.cs) e os que leem os textos da app, os docs, as línguas, o design e as regras do repo
if (args is ["--promessas"])
{
    Paths.Ensure();
    PromessasTests.Run(Check); SettingsNiveisTests.Run(Check); Usabilidade2Tests.Run(Check); TourPontosAplicadosTests.Run(Check); RevisaoATests.Run(Check); RevisaoHTests.Run(Check);
    ConnectionModoTests.Run(Check); PrimeiroArranqueTests.Run(Check); Textos15NovTests.Run(Check); ContatosVTests.Run(Check); OrganizacaoTests.Run(Check); AbertasTests.Run(Check);
    Correcoes123TextosPrivacidadeTests.Run(Check); PhoneSetupCaminhosTests.Run(Check); TelemoveisTests.Run(Check); Rename1Tests.Run(Check); SemLigacoesTests.Run(Check);
    await GuardFirewallTests.Run(Check); await ConfigRemotaTests.Run(Check); await NetworkBrokerTests.Run(Check); QaManualTests.Run(Check);
    LocTests.Run(Check); TurcoTests.Run(Check); DesignSyncTests.Run(Check); RepoPublicoTests.Run(Check); MarcadoresConflitoTests.Run(Check);
    return fails == 0 ? 0 : 1;
}
// Daqui para baixo é a suite. As partes leem estas linhas e correm as que lhes calham: uma classe por linha, "XTests.Run(Check);" (Partes.cs)
if (Partes.Pedida(args)) goto partes;
RegionPresetsTests.Run(Check);
if (args is ["--region-presets"]) return fails == 0 ? 0 : 1;
RegionGamesTests.Run(Check);
if (args is ["--region-games"])
{
    RegionTests.Run(Check, Check, includeLive: false);
    RegionTests.Continent(Check);
    LocTests.Run(Check);
    OrganizacaoTests.Run(Check);
    return fails == 0 ? 0 : 1;
}
DesempenhoTests.Run(Check);
OrcamentoDesempenhoTests.Run(Check);
// No GitHub Actions (CI=true) não há Steam, telemóvel nem IP de casa: o que depende deste PC é saltado em vez de falhar.
partes:
var ci = Environment.GetEnvironmentVariable("CI") == "true";
void Env(string name, bool ok, string detail = "")
{
    if (ci && !ok) Console.WriteLine($"SALTO {name} (depende do PC) {detail}");
    else Check(name, ok, detail);
}

Paths.Ensure();
if (Partes.Pedida(args)) { if (await Partes.Antes(args, Check, Env)) goto soltos; return await Partes.Depois(args, Check, Env, () => fails); }
// "--rotas-regioes": só os testes das rotas do Guard e da regra das regiões (RotasRegioesTests.cs), para os correr antes e depois de uma correção
if (args is ["--rotas-regioes"]) { RotasRegioesTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--mapa-calor": só os testes do mapa de cliques por botão (MapaCalorTests.cs, 1.1.1)
if (args is ["--mapa-calor"]) { MapaCalorTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--atualizacoes": só os das atualizações e da chave da API (AtualizacoesTests.cs)
if (args is ["--atualizacoes"]) { AtualizacoesTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--ping-maximo": só os testes do ping máximo do CS2 na Regions (RegioesPingMaximoTests.cs)
if (args is ["--ping-maximo"]) { RegioesPingMaximoTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--confirma-partida": só os testes da região onde a partida ficou (RegioesConfirmaPartidaTests.cs)
if (args is ["--confirma-partida"]) { RegioesConfirmaPartidaTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--travao": só os testes do travão das regiões (RegioesTravaoTests.cs)
if (args is ["--travao"]) { RegioesTravaoTests.Run(Check); RegioesConfirmaPartidaTests.Run(Check); RegioesPingViaTests.Run(Check); RegioesPingMaximoTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--ping-via": só os testes do ping "via" e do ping máximo gravado (RegioesPingViaTests.cs)
if (args is ["--ping-via"]) { RegioesPingViaTests.Run(Check); RegioesPingMaximoTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--jogar-em": só os testes do Play in da Regions (JogarEmTests.cs)
if (args is ["--jogar-em"]) { JogarEmTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--settings-atualizacoes": só os testes de Settings e atualizações (SettingsAtualizacoesTests.cs)
if (args is ["--settings-atualizacoes"]) { SettingsAtualizacoesTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--dotnet10": só os testes da passagem para o .NET 10 (Dotnet10Tests.cs)
if (args is ["--dotnet10"]) { Dotnet10Tests.Run(Check); return fails == 0 ? 0 : 1; }
// "--critico-resto": só os do resto da revisão crítica (CriticoRestoTests.cs), para os correr antes e depois
if (args is ["--critico-resto"]) { await CriticoRestoTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--consola-bans": só os de kicks e bans em contas novas (ConsolaBansTests.cs)
if (args is ["--consola-bans"]) { ConsolaBansTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--pergunta-sobre-pergunta": só os das perguntas que a app abre sozinha e não fecham a que está aberta (PerguntaSobrePerguntaTests.cs)
if (args is ["--pergunta-sobre-pergunta"]) { PerguntaSobrePerguntaTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--pergunta-depois-da-espera": só os das perguntas que vêm depois de uma espera e não fecham a que abriu entretanto
if (args is ["--pergunta-depois-da-espera"])
{
    PerguntaDepoisDaEsperaTests.Run(Check);
    PerguntaUpdateTests.Run(Check);
    PerguntaProtecaoTests.Run(Check);
    PerguntaHotspotTests.Run(Check);
    return fails == 0 ? 0 : 1;
}
// "--motivo-da-vigia": só os do motivo das automations de servidor em cada sessão do CS2 e do aviso sem consola (MotivoDaVigiaTests.cs)
if (args is ["--motivo-da-vigia"]) { MotivoDaVigiaTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--chat-nao-e-ban": só os do chat, das mensagens e dos nomes que não fazem bans (ChatNaoEBanTests.cs)
if (args is ["--chat-nao-e-ban"]) { ChatNaoEBanTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--guard-firewall": só os da Firewall do Guard por comportamento (GuardFirewallTests.cs)
if (args is ["--guard-firewall"]) { await GuardFirewallTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--firewall-0x80070002": só os da escrita de uma regra quando o Windows não a encontra a meio (FirewallNaoEncontraTests.cs)
if (args is ["--firewall-0x80070002"]) { FirewallNaoEncontraTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--protecao-verde": só os do verde "Protected" verificado (ProtecaoVerdeTests.cs e a parte do Guard em GuardFirewallTests.cs)
if (args is ["--protecao-verde"]) { ProtecaoVerdeTests.Run(Check); await GuardFirewallTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--fugas": só o oráculo de fugas e as sequências ao acaso (LeakInvariantTests.cs)
if (args is ["--fugas"]) { await LeakInvariantTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--update-por-casa": só os do Update com a proteção ligada (SaidaNoUpdateTests.cs)
if (args is ["--update-por-casa"]) { await SaidaNoUpdateTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--texto-pc-inteiro": o que o ecrã diz em Whole PC com o IP do telemóvel por verificar (TextoPcInteiroTests.cs), as línguas e os que leem os mesmos ficheiros
if (args is ["--texto-pc-inteiro"])
{
    await TextoPcInteiroTests.Run(Check); LocTests.Run(Check); TurcoTests.Run(Check); PluraisTests.Run(Check); Beta13AppTests.Run(Check); ProtecaoVerdeTests.Run(Check); await GuardFirewallTests.Run(Check);
    await Correcoes123OutrosJogosTests.Run(Check); Auditoria2Tests.Run(Check); RepoPublicoTests.Run(Check); PartesTests.Run(Check);
    return fails == 0 ? 0 : 1;
}
// "--saida-no-update": o Update com a proteção ligada não manda nada por casa (SaidaNoUpdateTests.cs), com os que correm ou leem o Guard.cs
if (args is ["--saida-no-update"])
{
    await SaidaNoUpdateTests.Run(Check); await GuardFirewallTests.Run(Check); await LeakInvariantTests.Run(Check); ProtecaoFirewallTests.Run(Check); ProtecaoVerdeTests.Run(Check); Protecao112Tests.Run(Check);
    Auditoria2Tests.Run(Check); Beta10Tests.Run(Check); Beta13AppTests.Run(Check); await Correcoes123RedeTests.Run(Check); await Correcoes123VoltarTests.Run(Check); await Correcoes123OutrosJogosTests.Run(Check);
    await Correcoes123FimDeSessaoTests.Run(Check); Critico112Tests.Run(Check); await CriticoRestoTests.Run(Check); await IphoneNov9Tests.Run(Check); PluraisTests.Run(Check); await Rede15NovTests.Run(Check);
    RevisaoATests.Run(Check); await RevisaoETests.Run(Check); await RevisaoGTests.Run(Check); RotasRegioesTests.Run(Check); SegundaPassagem27Tests.Run(Check); await TrocaIpConflitosTests.Run(Check);
    await Untangle12Tests.Run(Check); await TelemovelSaiuTests.Run(Check); RepoPublicoTests.Run(Check); PartesTests.Run(Check);
    return fails == 0 ? 0 : 1;
}
// "--protecao-modo": só os do TurnProtectionOff e do SetMode (ProtecaoModoTests.cs)
if (args is ["--protecao-modo"]) { ProtecaoModoTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--contas-desempenho": só os testes do lag com muitas contas (ContasDesempenhoTests.cs), para os correr antes e depois
if (args is ["--contas-desempenho"]) { ContasDesempenhoTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--privacidade": só os da privacidade (PrivacidadeTests.cs)
if (args is ["--privacidade"]) { PrivacidadeTests.Run(Check); PrivacidadeZipTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--janela-lugar": só os do sítio da janela, dos caminhos do Settings e do tour (JanelaLugarTests.cs)
if (args is ["--janela-lugar"]) { JanelaLugarTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--regioes-atalhos": só os dos presets, da leitura de hora a hora, da bandeja e do aviso de dados na Regions (RegioesAtalhosTests.cs)
if (args is ["--regioes-atalhos"]) { RegioesAtalhosTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--plafond": só os do plafond de dados móveis (PlafondTests.cs)
if (args is ["--plafond"]) { PlafondTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--rede-extra": só os do estado da Steam, do bufferbloat e do diagnóstico (RedeExtraTests.cs)
if (args is ["--rede-extra"]) { RedeExtraTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--plano-dados-rede": só os do plano de dados, teste de rede, partilha e diagnóstico (PlanoDadosRedeTests.cs)
if (args is ["--plano-dados-rede"]) { PlanoDadosRedeTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--sob-carga": só os do Test under load numa linha rápida e do que mostra enquanto corre (TesteSobCargaTests.cs)
if (args is ["--sob-carga"]) { TesteSobCargaTests.Run(Check); PlanoDadosRedeTests.Run(Check); RedeExtraTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--escala": só os da escala (EscalaTests.cs): milhares de marcados, centenas de contas, tetos dos ficheiros, Log rápido
if (args is ["--escala"]) { EscalaTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--limites": só os dos limites: centenas de milhares de jogos, milhares de conquistas, centenas de contas (LimitesTests.cs)
if (args is ["--limites"]) { LimitesTests.Run(Check); return fails == 0 ? 0 : 1; }
ContasDesempenhoTests.Run(Check);
EscalaTests.Run(Check);
LimitesTests.Run(Check);
PrivacidadeTests.Run(Check);
PrivacidadeZipTests.Run(Check);
// "--contas-configs": só os de Accounts, Configs e Settings > Steam (ContasConfigsTests.cs)
if (args is ["--contas-configs"]) { ContasConfigsTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--idle-conquistas": só os do Idle e Achievements (IdleConquistasTests.cs)
if (args is ["--idle-conquistas"]) { await IdleConquistasTests.Run(Check, Env); return fails == 0 ? 0 : 1; }
ContasConfigsTests.Run(Check);
// "--miras": só os dos códigos de partilha da mira, da biblioteca e de pôr uma mira em contas (CrosshairsTests.cs)
if (args is ["--miras"]) { CrosshairsTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--modulos": só os das páginas dos módulos e das peças comuns (PaginasModulosTests.cs)
if (args is ["--modulos"]) { PaginasModulosTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--atualizar": só os da atualização (a pergunta ao Windows, novas tentativas, o que se diz de cada falha) e os que leem o mesmo código
if (args is ["--atualizar"])
{
    NovaTentativaTests.Run(Check); SondaArranqueTests.Run(Check); ErroSemMensagemTests.Run(Check); FalhaAtualizacaoTests.Run(Check); TentarMaisTardeTests.Run(Check); BloqueioWindowsTests.Run(Check);
    AvisoVersaoTests.Run(Check); Atualizacao111Tests.Run(Check); FuncoesNovasTests.Run(Check);
    PercentagemDownloadTests.Run(Check); FicheiroPresoTests.Run(Check); await FecharDuranteDownloadTests.Run(Check); await FecharDuranteTrocaTests.Run(Check); CamadasRonda2Tests.Run(Check); RevisaoGTests.Run(Check);
    Untangle1106Tests.Run(Check); RevisaoETests.Run(Check); CamadasTests.Run(Check); SnapshotsRestauroTests.Run(Check);
    InstalacaoAtualizacaoTests.Run(Check); InstalarComJogoAbertoTests.Run(Check); SegundaPassagem27Tests.Run(Check); Protecao112Tests.Run(Check); CanaisTests.Run(Check); ContagemUTests.Run(Check);
    Estatisticas1_0Tests.Run(Check); AtualizacaoPaginasTests.Run(Check); AtualizacoesTests.Run(Check); Beta13TelemetriaTests.Run(Check); RevisaoDTests.Run(Check); RespostaCliquesTests.Run(Check); ErrosComSaidaTests.Run(Check); LocTests.Run(Check); TurcoTests.Run(Check); RepoPublicoTests.Run(Check);
    return fails == 0 ? 0 : 1;
}
CrosshairsTests.Run(Check);
// "--pros": só os da mira e do viewmodel de pros nas contas (MiraProsTests.cs)
if (args is ["--pros"]) { MiraProsTests.Run(Check); return fails == 0 ? 0 : 1; }
MiraProsTests.Run(Check);
// "--arranque": só os do arranque da janela aos passos (ArranqueAosPassosTests.cs)
if (args is ["--arranque"]) { await ArranqueAosPassosTests.Run(Check); return fails == 0 ? 0 : 1; }
await ArranqueAosPassosTests.Run(Check);
await ChegadaAutomacoesTests.Run(Check);
VoltarComSteamTests.Run(Check);
// Entradas que ninguém pediu e esperas que não se cancelavam (EntradasSozinhasTests.cs)
EntradasSozinhasTests.Run(Check);
// "--marcados": só os dos jogadores marcados: perfil, nota, visto, exportar e importar, Undo, várias, e o aspeto por link (JogadoresMarcadosTests.cs)
if (args is ["--marcados"]) { JogadoresMarcadosTests.Run(Check); return fails == 0 ? 0 : 1; }
JogadoresMarcadosTests.Run(Check);
PartilharTests.Run(Check);
// "--extras": só os dos drops semanais, cópia e restauro, Discord e centro de avisos (FuncoesNovasTests.cs)
if (args is ["--extras"]) { FuncoesNovasTests.Run(Check); SinoCopiaDropsTests.Run(Check); Sino3Tests.Run(Check); return fails == 0 ? 0 : 1; }
FuncoesNovasTests.Run(Check);
// Os ecrãs dos extras: o sino, o Backup no Settings e os drops nas Accounts (SinoCopiaDropsTests.cs)
SinoCopiaDropsTests.Run(Check);
// O que pode abrir por cima de quê: perguntas, camadas, a barra de cima e as teclas (CamadasTests.cs)
CamadasTests.Run(Check);
// A segunda ronda: a tua pergunta nunca é fechada por um comando, nada por cima do jogo, joins por fluxo, a fila volta a ver o estado (CamadasRonda2Tests.cs)
CamadasRonda2Tests.Run(Check);
// A terceira volta: Notifications no Settings, avisos resolvidos, cópias automáticas, somas, filtro, lote e histórico dos drops (Sino3Tests.cs)
Sino3Tests.Run(Check);
// A cópia e o restauro quando algo corre mal (CopiaRestauroTests.cs; "--copia-restauro" corre só estes)
CopiaRestauroTests.Run(Check);
// Falhas que não se viam: o Cancel antigo num Change IP de automação, o "ocupado" para sempre, o restauro que não escreveu, programas de rede (FalhasCaladasTests.cs; "--falhas-caladas")
if (args is ["--falhas-caladas"]) { FalhasCaladasTests.Run(Check); return fails == 0 ? 0 : 1; }
FalhasCaladasTests.Run(Check);
// Os ramos do Change IP com um telemóvel de mentira (mesmo IP, mesma gama, jitter, modo avião recusado, hotspot), o "ligar" que sai sempre,
// e a conta do que a suite salta (TrocaIpRamosTests.cs; "--troca-ip-ramos")
if (args is ["--troca-ip-ramos"]) { await TrocaIpRamosTests.Run(Check); await GuardFirewallTests.Run(Check); return fails == 0 ? 0 : 1; }
await TrocaIpRamosTests.Run(Check);
// Snapshots e restauro sem perder nada: substituir a meio, reinício falhado, listas vazias, snapshots a mais, servidores que saem (SnapshotsRestauroTests.cs; "--snapshots-restauro")
SnapshotsRestauroTests.Run(Check);
// "--discord": só os do Discord à medida de cada um: marcadores, limites, links, imagens e o ID próprio (DiscordPersonalizadoTests.cs)
if (args is ["--discord"]) { DiscordPersonalizadoTests.Run(Check); DiscordLivreTests.Run(Check); DiscordEmJogoTests.Run(Check); DiscordFicheiroTests.Run(Check); DiscordSoParaForaTests.Run(Check); return fails == 0 ? 0 : 1; }
// O Discord sem fugas: a imagem acaba onde acaba, a imagem própria só da internet, o join da app e o console (DiscordSoParaForaTests.cs)
DiscordSoParaForaTests.Run(Check);
DiscordPersonalizadoTests.Run(Check);
DiscordLivreTests.Run(Check);
// O logo sem depender do site, nenhuma imagem do site em falta, e o sítio sem console.log (DiscordEmJogoTests.cs)
DiscordEmJogoTests.Run(Check);
// A imagem do PC para o Discord: tipos, tamanho, limpeza do EXIF e o envio a um catbox falso (DiscordFicheiroTests.cs)
DiscordFicheiroTests.Run(Check);
// "--limpeza": só os da limpeza da Steam numa pasta Steam falsa (LimpezaSteamTests.cs)
if (args is ["--limpeza"]) { LimpezaSteamTests.Run(Check); return fails == 0 ? 0 : 1; }
LimpezaSteamTests.Run(Check);
// "--automacoes": só os das automações (motor com um mundo falso, limites, proteção, Testar sem fazer, as da app) (AutomacoesTests.cs)
if (args is ["--automacoes"]) { AutomacoesTests.Run(Check); AutomacoesCombinadasTests.Run(Check); AutomacoesServidorTests.Run(Check); QuebraEProtecaoTests.Run(Check); AutomacoesTextoTests.Run(Check); AutomacoesGatilhosNovosTests.Run(Check); return fails == 0 ? 0 : 1; }
AutomacoesTests.Run(Check);
// Automações do servidor: jogador marcado entra, poucos jogadores, cadeia de servidores, fechar o CS2, esperar que saia (AutomacoesServidorTests.cs)
AutomacoesServidorTests.Run(Check);
// Várias automações ao mesmo tempo, eventos repetidos e fora de ordem, meia-noite, hora mudada, suspensão, ciclos (AutomacoesCombinadasTests.cs)
AutomacoesCombinadasTests.Run(Check);
// Automações em texto: o formato para as AIs, Copy as text, Paste automation, Text for your AI (AutomacoesTextoTests.cs)
AutomacoesTextoTests.Run(Check);
// Os gatilhos novos: ligação perdida, lag do servidor, um servidor vigiado com lugar, mapas no next-server (AutomacoesGatilhosNovosTests.cs, 1.2.1)
AutomacoesGatilhosNovosTests.Run(Check);
// A ligação fraca não tira o PC inteiro com o CS2 onde a app não vê; o sino espera pela regra do CS2 (QuebraEProtecaoTests.cs)
QuebraEProtecaoTests.Run(Check);
// "--adb-partida": só os do adb durante o jogo, sem telemóvel e com ele (AdbPartidaTests.cs, 1.1.1)
if (args is ["--adb-partida"]) { AdbPartidaTests.Run(Check); return fails == 0 ? 0 : 1; }
AdbPartidaTests.Run(Check);
// "--ideias": só os das ideias de funções (IdeasTests.cs)
if (args is ["--ideias"]) { IdeasTests.Run(Check); return fails == 0 ? 0 : 1; }
IdeasTests.Run(Check);
// "--formulario": só os do formulário Report a problem (FormularioTests.cs); com SRT_FEEDBACK_LOCAL=<url> também contra um Worker local
if (args is ["--formulario"]) { FormularioTests.Run(Check); return fails == 0 ? 0 : 1; }
FormularioTests.Run(Check);
// "--respostas": só os das respostas do programador ao formulário (RespostasTests.cs)
if (args is ["--respostas"]) { await RespostasTests.Run(Check); return fails == 0 ? 0 : 1; }
await RespostasTests.Run(Check);
// "--nome-dentro": só os do nome Pickroute por dentro e da mudança de uma cópia da pasta antiga (NomeDentroTests.cs)
if (args is ["--nome-dentro"]) { await NomeDentroTests.Run(Check); return fails == 0 ? 0 : 1; }
await NomeDentroTests.Run(Check);
Atualizacao111Tests.Run(Check);
await Desinstalar120Tests.Run(Check);
// "--pasta-antiga": só os da pasta de instalação antiga depois da mudança (PastaAntigaTests.cs)
if (args is ["--pasta-antiga"]) { await PastaAntigaTests.Run(Check); return fails == 0 ? 0 : 1; }
await PastaAntigaTests.Run(Check);
// "--instalacao": só os da instalação, da mudança de pasta e da atualização (InstalacaoAtualizacaoTests.cs)
if (args is ["--instalacao"]) { InstalacaoAtualizacaoTests.Run(Check); return fails == 0 ? 0 : 1; }
InstalacaoAtualizacaoTests.Run(Check);
// "--copias": só os das cópias datadas e dos cortes a meio (CopiasECortesTests.cs)
if (args is ["--copias"]) { CopiasECortesTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--crash-report": só os do relatório de crash da 1.1.2 (CrashReportTests.cs)
if (args is ["--crash-report"]) { CrashReportTests.Run(Check); return fails == 0 ? 0 : 1; }
// "--revisao-e": o Guard, as rotas, o fecho e o cadeado de uma cópia (RevisaoETests.cs)
if (args is ["--revisao-e"]) { await RevisaoETests.Run(Check); return fails == 0 ? 0 : 1; }
// "--gsi": o Game State Integration do CS2 (GameStateTests.cs)
if (args is ["--gsi"]) { await GameStateTests.Run(Check); return fails == 0 ? 0 : 1; }
CrashReportTests.Run(Check);
// Sem avisos de crash falsos (Windows a desligar, atualização, segunda cópia, PC a dormir, diálogos) e sem perder dados num crash (FechoLimpoTests.cs)
FechoLimpoTests.Run(Check);
// "--critico-112": só as correções da revisão crítica que entram na 1.1.2 (Critico112Tests.cs)
if (args is ["--critico-112"]) { Critico112Tests.Run(Check); return fails == 0 ? 0 : 1; }
Critico112Tests.Run(Check);
// "--usb-apos-chamada": o telemóvel sai do USB com o cabo ligado (uma chamada): nada sem serial, o adb recomeça uma vez, o Phone setup diz o que fazer (UsbAposChamadaTests.cs)
if (args is ["--usb-apos-chamada"]) { UsbAposChamadaTests.Run(Check); return fails == 0 ? 0 : 1; }
UsbAposChamadaTests.Run(Check);
// "--troca-ip-cabo": o Change IP com o cabo a cair e a voltar a meio de cada passo, e o Cancel em cada passo (TrocaIpCaboTests.cs)
if (args is ["--troca-ip-cabo"]) { await TrocaIpCaboTests.Run(Check); return fails == 0 ? 0 : 1; }
await TrocaIpCaboTests.Run(Check);
UiSmokeTests.Run(Check);
MarcadoresConflitoTests.Run(Check);
CartaoPartilharTests.Run(Check);
// "--protecao-112": só as correções de segurança da 1.1.2 (Protecao112Tests.cs)
if (args is ["--protecao-112"]) { Protecao112Tests.Run(Check); return fails == 0 ? 0 : 1; }
Protecao112Tests.Run(Check);
FuncionamentoPaginasTests.Run(Check);

// As verificações soltas, escritas aqui e não numa classe: ficam entre "soltos:" e o Partes.Depois, e nas partes correm todas juntas
soltos:
// Durações dos cooldowns
Check("21h", Fmt.ParseDuration("21h") == TimeSpan.FromHours(21));
Check("3d 4h", Fmt.ParseDuration("3d 4h") == TimeSpan.FromHours(76));
Check("181d", Fmt.ParseDuration("181d") == TimeSpan.FromDays(181));
Check("90m", Fmt.ParseDuration("90m") == TimeSpan.FromMinutes(90));
Check("36 (horas)", Fmt.ParseDuration("36") == TimeSpan.FromHours(36));
Check("lixo", Fmt.ParseDuration("abc") == null);
Check("Fmt.Left 181d (sem a unidade a zero)", Fmt.Left(TimeSpan.FromDays(181)) == "181 d", Fmt.Left(TimeSpan.FromDays(181)));

// VDF: ida e volta numa cópia do loginusers.vdf
var dir = Steam.InstallDir();
Env("Steam encontrado", dir != null, dir ?? "");
var lu = dir == null ? null : Path.Combine(dir, "config", "loginusers.vdf");
if (lu != null && File.Exists(lu))
{
    var text = File.ReadAllText(lu);
    var a = VdfNode.Parse(text);
    var b = VdfNode.Parse(a.Write());
    Check("VDF ida e volta", a.Write() == b.Write());
    var accs = Steam.ReadAccounts();
    Check("Contas lidas", accs.Count > 0, $"{accs.Count} conta(s)");
    foreach (var x in accs) Console.WriteLine($"     {x.SteamId}  persona={x.PersonaName}  recente={x.MostRecent}");
    Console.WriteLine("     ativa: " + (Steam.ActiveSteamId() ?? "nenhuma"));
}
var sample = VdfNode.Parse("\"users\"\n{\n\t\"765\"\n\t{\n\t\t\"AccountName\"\t\t\"a\\\"b\"\n\t\t\"MostRecent\"\t\t\"1\"\n\t}\n}\n");
Check("VDF aspas escapadas", sample.Child("users").Child("765").Get("AccountName") == "a\"b");

// Perfil público (conta conhecida da Valve)
try
{
    var p = await Steam.FetchProfile("76561197960287930", null);
    Env("Perfil público", p.Persona != null, $"{p.Persona} · VAC {p.VacBans} · nível {p.Level} · limitada {p.Limited}");
}
catch (Exception ex) { Env("Perfil público", false, ex.Message); }

// Steam na mesma saída: blocos da Valve e a ligação do steam.exe (só leitura)
Check("CM de Madrid é da Valve", Net.IsValve("155.133.246.36"));
Check("CM de Londres é da Valve", Net.IsValve("162.254.196.79"));
Check("CM de Paris é da Valve", Net.IsValve("185.25.182.20"));
Check("1.1.1.1 não é da Valve", !Net.IsValve("1.1.1.1"));
Check("Servidor da lista não é da Valve", !Net.IsValve("203.0.113.37"));
Check("IP de teste do bloco", Net.ProbeIp("155.133.224.0/19") == "155.133.224.1", Net.ProbeIp("155.133.224.0/19"));
var link = Net.ReadSteamLink();
Check("Ligação do Steam lida", true, link.Connected ? $"{link.Keys.Count} ligação(ões) pela(s) placa(s) {string.Join(", ", link.LocalIps)}" : (Steam.IsRunning ? "Steam aberto mas sem ligação à Valve" : "Steam fechado"));
foreach (var k in link.Keys) Console.WriteLine("     " + k);
// A mesma leitura num programa com ligações abertas (prova que a tabela TCP é bem lida mesmo sem o Steam aberto).
var other = new[] { "firefox", "chrome", "msedge", "Code", "svchost" }.Select(p => (p, l: Net.ReadLink(p, _ => true))).FirstOrDefault(x => x.l.Connected);
Env("Tabela TCP lida", other.l != null, other.l == null ? "nenhum programa com ligações" : $"{other.p}: {other.l.Keys.Count} ligação(ões), IP local {string.Join(", ", other.l.LocalIps)}, ex. {other.l.Keys.First()}");

#if PRIVADO
// Diagnóstico: gravar e exportar para uma pasta de teste (nunca o Ambiente de trabalho). Só na build de desenvolvimento.
Diag.Write("teste", new { a = 1, texto = "ação" });
var zipDir = Path.Combine(Path.GetTempPath(), "srt-teste-zip-" + Guid.NewGuid().ToString("N")[..8]);   // its own: two suites at once made the same zip name
Directory.CreateDirectory(zipDir);
var zipPath = Diag.Export("agora de teste", "{}", Steam.InstallDir(), null, zipDir);
using (var z = System.IO.Compression.ZipFile.OpenRead(zipPath))
{
    var names = z.Entries.Select(e => e.FullName).ToList();
    Check("Zip com o diagnóstico", names.Any(n => n.StartsWith("diag/")), string.Join(", ", names));
    Check("Zip com o registo de ligação do Steam", dir == null || names.Contains("steam/connection_log.txt"));
    var conn = z.GetEntry("steam/connection_log.txt");
    if (conn != null)
    {
        var t = new StreamReader(conn.Open()).ReadToEnd();
        Check("IP externo do Steam tapado", !System.Text.RegularExpressions.Regex.IsMatch(t, @"external address = '[0-9a-f:.]+'"));
    }
    var d = new StreamReader(z.GetEntry(names.First(n => n.StartsWith("diag/"))).Open()).ReadToEnd();
    Check("Linha do diagnóstico em JSON", d.Contains("\"k\":\"teste\"") && d.Contains("ação"), d.Trim().Split('\n').Last());
}
try { Directory.Delete(zipDir, true); } catch { }
#endif

// Registo de ligação do Steam (cópia do ficheiro trazido do outro PC, se existir)
var sample2 = args.FirstOrDefault(a => a.EndsWith("connection_log.txt"));
if (sample2 != null)
{
    var copy = Path.Combine(Path.GetTempPath(), "srt-conn-teste-" + Environment.ProcessId + ".txt");   // one per run: two suites at once share the temp folder
    File.Copy(sample2, copy, true);
    var w = new SteamLogWatcher();
    var first = w.Poll(copy);
    Check("1.ª leitura só acerta o estado", first.Count == 0);
    Check("Sessão lida do registo", w.Online == true, $"login {w.LastLogon:HH:mm:ss} · queda {w.LastDrop:HH:mm:ss}");
    File.AppendAllText(copy, "[2026-10-27 12:50:00] [Logged Off, 4, 0] [U:1:1] ConnectionDisconnected('I/O Operation Failed') : 'OK' (155.133.250.4:27022, WebSocket)" + "\n");
    var ev = w.Poll(copy);
    Check("Queda apanhada", ev.Count == 1 && ev[0].Kind == "dropped" && w.Online == false, string.Join(" | ", ev.Select(e => e.Kind)));
    File.AppendAllText(copy, "[2026-10-27 12:50:11] [Logged On, 4, 7] [U:1:1] RecvMsgClientLogOnResponse() : processing complete\n"
        + "[2026-10-27 12:50:12] [Logged On, 4, 7] [U:1:1] LogOff()\n"
        + "[2026-10-27 12:50:12] [Logged Off, 0, 0] [U:1:1] ConnectionDisconnected('Disconnected By Remote Host') : 'OK' (1.2.3.4:1, WebSocket)\n"
        + "[2026-10-27 12:50:12] [Logged Off, 0, 0] [U:1:1] ConnectionDisconnected() not auto reconnecting due to user initiated logoff\n");
    ev = w.Poll(copy);
    Check("Login e saída normal", string.Join(",", ev.Select(e => e.Kind)) == "online,logging-off,offline", string.Join(",", ev.Select(e => e.Kind)));
}

// Rede (só leitura)
var ads = Net.Scan();
Check("Placas lidas", ads.Count > 0, $"{ads.Count}");
foreach (var ad in ads.Where(x => x.Up)) Console.WriteLine($"     [{ad.Index}] {ad.Kind,-16} {ad.Name} · {ad.Description} · {ad.LocalIp} gw {ad.Gateway}");
var best = Net.BestInterface("1.1.1.1");
Env("Rota escolhida pelo Windows", best > 0, $"IF {best}");
Console.WriteLine("     Firewall: " + (Firewall.CheckEnabled() ?? "ligado"));
var routes = await Net.ListRoutes();
Env("Tabela de rotas lida (netsh)", routes?.Count > 0, $"{routes?.Count ?? 0} rotas");
var ip = await Net.AnyPublicIp();
Env("IP público", ip != null, ip == null ? "" : Fmt.MaskIp(ip));
var home = await Net.HomePublicIp(best);
Env("IP de casa pela placa certa", home != null && home == ip, home == null ? "" : Fmt.MaskIp(home));
var wrong = await Net.HomePublicIp(best + 1000);
Check("Recusa medir por uma placa que não é a usada", wrong == null);
var echo = await Net.EgressPublicIp(new Adapter { Index = best, LocalIp = ads.FirstOrDefault(x => x.Index == best)?.LocalIp });
Env("Teste de IP pelo 1.0.0.1", echo == ip, echo == null ? "" : Fmt.MaskIp(echo));
var adb = Adb.Find();
Console.WriteLine("     ADB: " + (adb ?? "não encontrado"));
if (adb != null) { var st = await Adb.Status(adb); Console.WriteLine("     telemóvel: " + (st?.State ?? "?") + " " + st?.Summary); }

// Saída Wi-Fi presa ao nome da rede
var wifi = ads.FirstOrDefault(x => x.IsWifi && x.Up);
if (wifi != null)
{
    Check("Nome da rede Wi-Fi lido", wifi.Ssid != null, wifi.Ssid == null ? "" : "(" + wifi.Ssid.Length + " letras)");
    Check("Wi-Fi na rede guardada conta como saída", Net.PickEgress(ads, wifi.Id, wifi.Ssid) != null);
    var none = Net.PickEgress(ads, wifi.Id, "OutraRede", out var why);
    Check("Wi-Fi noutra rede NÃO conta como saída", none == null, why);
}
// Intervalos do kill switch
var ranges = Firewall.AllExcept("192.168.43.5");
Check("Intervalos à volta do IP local", ranges.StartsWith("0.0.0.0-192.168.43.4,192.168.43.6-255.255.255.255,::-"), ranges);

// alpha.3: verificação a sério da regra (cobertura dos intervalos, não o texto)
const string V6 = "::-ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff";
Check("Cobertura: AllExcept passa", Firewall.CoversAllExcept(ranges, "192.168.43.5"));
Check("Cobertura: IP isolado em vez de intervalo", Firewall.CoversAllExcept("0.0.0.0-192.168.43.3,192.168.43.4,192.168.43.6-255.255.255.255," + V6, "192.168.43.5"));
Check("Cobertura: com máscara /1", Firewall.CoversAllExcept("0.0.0.0/1,128.0.0.0-192.168.43.4,192.168.43.6-255.255.255.255," + V6, "192.168.43.5"));
Check("Cobertura: falta o IPv6", !Firewall.CoversAllExcept("0.0.0.0-192.168.43.4,192.168.43.6-255.255.255.255", "192.168.43.5"));
Check("Cobertura: buraco no meio", !Firewall.CoversAllExcept("0.0.0.0-10.0.0.0,10.0.0.2-192.168.43.4,192.168.43.6-255.255.255.255," + V6, "192.168.43.5"));
Check("Cobertura: IP permitido bloqueado", !Firewall.CoversAllExcept("0.0.0.0-255.255.255.255," + V6, "192.168.43.5"));
Check("Cobertura: só um IP (regra mexida à mão)", !Firewall.CoversAllExcept("10.9.9.9", "192.168.43.5"));
Check("Cobertura: IP permitido nas pontas", Firewall.CoversAllExcept(Firewall.AllExcept("0.0.0.0"), "0.0.0.0") && Firewall.CoversAllExcept(Firewall.AllExcept("255.255.255.255"), "255.255.255.255"));
Check("Cobertura: IPv6 escrito como ::/0", Firewall.CoversAllExcept("0.0.0.0-192.168.43.4,192.168.43.6-255.255.255.255,::/0", "192.168.43.5"));
Check("Regra inexistente não conta como verificada", !Firewall.Verify("CS2IPChanger teste inexistente", new[] { "203.0.113.9" }, "192.168.43.5"));

// alpha.3: o ADB só arranca se for assinado pela Google
var adbFound = Adb.Find();
Check("ADB encontrado é da Google", adbFound == null || Adb.IsGoogleSigned(adbFound), adbFound ?? "sem ADB");
Check("Ficheiro da Microsoft não passa por ADB", !Adb.IsGoogleSigned(Path.Combine(Environment.SystemDirectory, "notepad.exe")));
var fake = Path.Combine(Path.GetTempPath(), "srt-adb-falso-" + Environment.ProcessId + ".exe");   // one per run: two suites at once share the temp folder
File.WriteAllBytes(fake, new byte[] { 0x4D, 0x5A, 0, 0 });
Check("Ficheiro sem assinatura não passa por ADB", !Adb.IsGoogleSigned(fake));

// alpha.3: as rotas da app ficam em disco (um crash não as perde)
var owned = Paths.File("owned.json");
var ownedBefore = File.Exists(owned) ? File.ReadAllText(owned) : null;
Store.Save(owned, new Guard.OwnedState { Routes = new() { "203.0.113.9/32|99|10.0.0.1" }, MetricIf = 42, Boot = DateTime.Now.AddMilliseconds(-Environment.TickCount64) });
var g = new Guard();
var gRoutes = (HashSet<string>)typeof(Guard).GetField("_ownedRoutes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(g);
var gMetric = (int)typeof(Guard).GetField("_metricAppliedTo", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(g);
// Como admin (o runner do GitHub) a pasta dos testes é do utilizador, e o owned.json de lá não conta
var ownedIgnored = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)
    && Adb.UsersCanWrite(Paths.Data);
if (ownedIgnored) Check("Rotas da app: owned.json de pasta do utilizador ignorado como admin", gRoutes.Count == 0 && gMetric == -1);
else Check("Rotas da app lidas do disco", gRoutes.Contains("203.0.113.9/32|99|10.0.0.1") && gMetric == 42);
Store.Save(owned, new Guard.OwnedState { Routes = new() { "203.0.113.9/32|99|10.0.0.1" }, MetricIf = 42, Boot = DateTime.Now.AddDays(-1) });
var g2 = (HashSet<string>)typeof(Guard).GetField("_ownedRoutes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(new Guard());
Check("Rotas de antes de reiniciar o PC ignoradas", g2.Count == 0);
// Rotas que o Windows já apagou com a placa (partilha desligada) deixam de ser da app; antes o Log repetia-se a cada 5 s
Store.Save(owned, new Guard.OwnedState { Routes = new() { "155.133.224.0/19|9999|192.0.2.1", "0.0.0.0/1|9999|192.0.2.1" }, Boot = DateTime.Now.AddMilliseconds(-Environment.TickCount64) });
var g3 = new Guard();
var g3Routes = (HashSet<string>)typeof(Guard).GetField("_ownedRoutes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(g3);
var logged = new List<string>();
Action<LogEntry> onLog = e => { lock (logged) logged.Add(e.Text); };
Log.Added += onLog;
await (Task)typeof(Guard).GetMethod("RemovePrefixRoutes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(g3, new object[] { Net.ValvePrefixes, new List<Adapter>() });
await (Task)typeof(Guard).GetMethod("RemoveSplitRoutes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(g3, new object[] { new List<Adapter>() });
Check("Rotas que já não existem saem da lista da app", g3Routes.Count == 0, string.Join(",", g3Routes));
Log.Added -= onLog;
Check("...sem a linha \"Steam through the phone turned off\"", !logged.Any(l => l.Contains("turned off")), string.Join(" | ", logged));
Check("Sem nada aplicado, fechar não mexe na placa do telemóvel", !g3.PcOffPhoneApplied);
if (ownedBefore == null) File.Move(owned, owned + ".teste-" + DateTime.Now.Ticks); else File.WriteAllText(owned, ownedBefore);

// Kick e ban na consola do CS2: só nas linhas do próprio motor (o canal logo a seguir à hora, as palavras dele, o código). As formas
// curtas sem canal ("Disconnect: …") eram do Source 1 e um jogador chamado "Disconnect" escreve-as no chat: já não contam.
foreach (var l in new[] {
    "[Client] Disconnected from server: NETWORK_DISCONNECT_BANADDED",
    "[Networking] Disconnected from server: NETWORK_DISCONNECT_KICKBANADDED",
    "[Client] Disconnecting from server: NETWORK_DISCONNECT_REJECT_BANNED",
    "[Client] Disconnected from server: Banned by admin (cheating)" })
    Check("Ban: " + l, Cs2Console.Classify(l) == KickKind.Ban, Cs2Console.Classify(l).ToString());
foreach (var l in new[] {
    "[Client] Disconnected from server: Kicked by Console.",
    "[Client] Disconnected from server: NETWORK_DISCONNECT_KICKED",
    "[Client] Disconnected from server: NETWORK_DISCONNECT_KICKED_VOTEDOFF",
    "[NetSteamConn] Steam Net connection #2876 UDP steamid:85568392932 closed by peer, reason 2039: NETWORK_DISCONNECT_KICKED_IDLE",
    "[Client] Disconnecting from server: Kicked by admin" })
    Check("Kick: " + l, Cs2Console.Classify(l) == KickKind.Kick, Cs2Console.Classify(l).ToString());
foreach (var l in new[] {
    "[Client] Disconnected from server: NETWORK_DISCONNECT_DISCONNECT_BY_USER",
    "[Client] Disconnecting from server: NETWORK_DISCONNECT_EXITING",
    "[Client] Disconnecting from server: Server shutting down",
    "[Client] Disconnecting from server: NETWORK_DISCONNECT_CHANGELEVEL",
    "[Client] Disconnected from server: NETWORK_DISCONNECT_KICKED_NOSTEAMLOGIN",
    // As formas curtas sem canal já não são do motor
    "Disconnect: NETWORK_DISCONNECT_BANADDED",
    "Connection rejected by server: NETWORK_DISCONNECT_REJECT_BANNED",
    "Disconnect: You have been banned from this server.",
    "Server rejected connection: banned (permanent)",
    "CL:  Disconnected: Banned by admin (cheating)",
    "Disconnect: Kicked by Console.",
    // Uma frase sozinha, sem código nem desconexão, é só pista (o chat de outro jogador também a diz)
    "You have been permanently banned from this server",
    "[ALL] Player1: kick him, he got banned yesterday lol",
    "[ALL] someone: disconnect and get banned",
    "*DEAD* [CT] Bob: disconnected kick",
    "Player Bob left the game (Kicked by Console)",
    "] kick bob",
    "Vote to kick Bob passed",
    "[SM] Banned player \"Bob\" (minutes: 30)",
    "Connected to 203.0.113.10:27015",
    "" })
    Check("Não é kick: " + (l == "" ? "(vazia)" : l), !Cs2Console.Acts(Cs2Console.Classify(l)), Cs2Console.Classify(l).ToString());
Check("Saída normal fica como amostra", Cs2Console.IsDisconnect("Disconnect: NETWORK_DISCONNECT_DISCONNECT_BY_USER"));
Check("Chat não fica como amostra", !Cs2Console.IsDisconnect("[ALL] Bob: disconnect lol"));
Check("Caminho do console.log", Cs2Console.LogPath(@"D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe")
    == @"D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game\csgo\console.log");
Check("Sem cs2.exe, sem caminho", Cs2Console.LogPath(null) == null);

// Leitura do console.log aos bocados
var clog = Path.Combine(Path.GetTempPath(), "srt-teste-console-" + Environment.ProcessId + ".log");
File.WriteAllText(clog, "antiga 1\nantiga 2\n");
var tail = new ConsoleTail();
Check("Tail: a 1.ª leitura salta o que já lá estava", tail.ReadNew(clog).Count == 0);
File.AppendAllText(clog, "nova 1\r\nnova 2\nmeia");
var t1 = tail.ReadNew(clog);
Check("Tail: só linhas completas", t1.SequenceEqual(new[] { "nova 1", "nova 2" }), string.Join("|", t1));
File.AppendAllText(clog, " linha\n");
var t2 = tail.ReadNew(clog);
Check("Tail: a linha a meio chega inteira", t2.SequenceEqual(new[] { "meia linha" }), string.Join("|", t2));
File.WriteAllText(clog, "recomeço\n");
var t3 = tail.ReadNew(clog);
Check("Tail: ficheiro recomeçado lê-se do início", t3.SequenceEqual(new[] { "recomeço" }), string.Join("|", t3));
Check("Tail: sem ficheiro, nada", tail.ReadNew(clog + ".nao").Count == 0);

// /16 depois de trocar o IP
Check("/16 de um IPv4", IpRange.Slash16("198.51.100.23") == "198.51");
Check("/16 de IPv6 ou lixo é nulo", IpRange.Slash16("2001:db8::1") == null && IpRange.Slash16("lixo") == null && IpRange.Slash16(null) == null);
Check("Mesmo /16", IpRange.Same16("198.51.100.23", "198.51.7.200"));
Check("Outro /16", !IpRange.Same16("198.51.100.23", "198.52.100.23") && !IpRange.Same16("198.51.100.23", null));
Check("Gama nova face ao histórico", IpRange.FirstSame16("203.0.113.5", new[] { "198.51.100.23", "192.0.2.9" }) == null);
Check("Gama repetida face ao histórico", IpRange.FirstSame16("198.51.3.4", new[] { "192.0.2.9", "198.51.100.23" }) == "198.51.100.23");
Check("Histórico vazio = gama nova", IpRange.FirstSame16("198.51.3.4", Array.Empty<string>()) == null);

// Versões (SemVer) e o ficheiro .sha256
Check("alpha.10 > alpha.9", Updater.Compare("0.1.0-alpha.10", "0.1.0-alpha.9") > 0);
Check("v e +dev ignorados", Updater.Compare("v0.1.0-alpha.3", "0.1.0-alpha.3+dev") == 0);
Check("Final > pré-release", Updater.Compare("0.1.0", "0.1.0-alpha.10") > 0);
Check("0.2.0-alpha.1 > 0.1.9", Updater.Compare("0.2.0-alpha.1", "0.1.9") > 0);
Check("1.10.0 > 1.9.0", Updater.Compare("1.10.0", "1.9.0") > 0);
Check("alpha < beta", Updater.Compare("0.1.0-alpha.5", "0.1.0-beta.1") < 0);
Check("alpha < alpha.1", Updater.Compare("0.1.0-alpha", "0.1.0-alpha.1") < 0);
Check("Número < texto", Updater.Compare("1.0.0-1", "1.0.0-alpha") < 0);
Check("Versão inválida é a mais antiga", Updater.Compare("lixo", "0.0.1") < 0 && !Updater.IsNewer("lixo", "0.1.0"));
Check("alpha.4 é nova para alpha.3+dev", Updater.IsNewer("v0.1.0-alpha.4", "0.1.0-alpha.3+dev"));
Check("A mesma versão não é nova", !Updater.IsNewer("0.1.0-alpha.3", "0.1.0-alpha.3+dev"));
Check("Números enormes não rebentam", Updater.Compare("0.1.0-alpha.99999999999999999999999999999999", "0.1.0-alpha.9") > 0);

const string H = "6c8658ebc2d8b898e0c79355b405809752bc937d21f6fa3c740f0605186b1747";
Check(".sha256 normal", Updater.ParseSha256(H + "  Pickroute.exe\n") == H);
Check(".sha256 de uma release antiga, com o nome antigo do exe", Updater.ParseSha256(H + "  CS2IPChanger.exe\n", AppIds.LegacyExeName) == H);
Check(".sha256 em maiúsculas e com *", Updater.ParseSha256(H.ToUpperInvariant() + " *Pickroute.exe\r\n") == H);
Check(".sha256 só com o hash", Updater.ParseSha256(H) == H);
Check(".sha256 de outro ficheiro", Updater.ParseSha256(H + "  outro.exe") == null);
// Segunda linha com outro hash: o release-key.mjs verificava a 1.ª e a app usava a do exe
Check(".sha256 com várias linhas é recusado", Updater.ParseSha256(new string('a', 64) + "  outro.zip\n" + H + "  Pickroute.exe\n") == null);
Check(".sha256 com o exe duas vezes é recusado", Updater.ParseSha256(H + "  Pickroute.exe\n" + new string('b', 64) + "  Pickroute.exe\n") == null);
Check(".sha256 com BOM e linhas em branco", Updater.ParseSha256("﻿\n" + H + "  Pickroute.exe\r\n\r\n") == H);
Check(".sha256 curto ou lixo", Updater.ParseSha256(H[..63] + "  CS2IPChanger.exe") == null && Updater.ParseSha256("") == null && Updater.ParseSha256(null) == null);

var relJson = """
[
  {"tag_name":"v0.1.0-alpha.11","draft":true,"html_url":"https://github.com/Sepd0x/cs2-ip-changer/releases/tag/v0.1.0-alpha.11","assets":[]},
  {"tag_name":"v0.1.0-alpha.12","draft":false,"prerelease":true,"html_url":"https://github.com/Sepd0x/cs2-ip-changer/releases/tag/v0.1.0-alpha.12",
   "assets":[{"name":"CS2IPChanger.exe","browser_download_url":"https://github.com/Sepd0x/cs2-ip-changer/releases/download/v0.1.0-alpha.12/CS2IPChanger.exe"}]},
  {"tag_name":"v0.1.0-alpha.9","draft":false,"prerelease":false,"html_url":"https://github.com/Sepd0x/cs2-ip-changer/releases/tag/v0.1.0-alpha.9",
   "assets":[{"name":"CS2IPChanger.exe","browser_download_url":"https://github.com/Sepd0x/cs2-ip-changer/releases/download/v0.1.0-alpha.9/CS2IPChanger.exe"}]},
  {"tag_name":"v0.1.0-alpha.10","draft":false,"prerelease":false,"html_url":"https://github.com/Sepd0x/cs2-ip-changer/releases/tag/v0.1.0-alpha.10",
   "assets":[{"name":"CS2IPChanger.exe","browser_download_url":"https://github.com/Sepd0x/cs2-ip-changer/releases/download/v0.1.0-alpha.10/CS2IPChanger.exe"},
             {"name":"CS2IPChanger.exe.sha256","browser_download_url":"https://evil.example/CS2IPChanger.exe.sha256"}]},
  {"tag_name":"nightly","draft":false,"assets":[]}
]
""";
var rel = Updater.PickLatest(relJson);
Check("Release mais alta (sem rascunhos nem pre-releases, que são as retiradas)", rel?.Version == "0.1.0-alpha.10", rel?.Version);
Check("Exe do próprio repo aceite", rel?.ExeUrl == "https://github.com/Sepd0x/cs2-ip-changer/releases/download/v0.1.0-alpha.10/CS2IPChanger.exe");
Check("Link de fora do repo ignorado", rel?.ShaUrl == null);
Check("Página da release", rel?.PageUrl == "https://github.com/Sepd0x/cs2-ip-changer/releases/tag/v0.1.0-alpha.10");
Check("Lista vazia", Updater.PickLatest("[]") == null);

// Linhas reais da consola do CS2
Check("Real: ban KICKBANADDED (Netchan)", Cs2Console.Classify("10/27 22:49:25 [Networking] Netchan 'server' closed unexpectedly: NETWORK_DISCONNECT_KICKBANADDED") == KickKind.Ban);
Check("Real: ban KICKBANADDED (fase de ligação)", Cs2Console.Classify("10/27 22:49:25 [Client] Disconnection during connection phase. Sign-on state: 5 (SIGNONSTATE_SPAWN). Disconnect reason: NETWORK_DISCONNECT_KICKBANADDED.") == KickKind.Ban);
// O timeout deixou de ser "nada": é "sem resposta" (oferece novo IP), nunca kick nem ban
Check("Real: timeout é sem resposta, não kick", Cs2Console.Classify("10/27 22:22:28 [Client] Disconnected from server: NETWORK_DISCONNECT_TIMEDOUT") == KickKind.NoAnswer);
Check("Real: sair à mão não é kick", Cs2Console.Classify("10/27 22:46:58 [Client] Disconnected from server: NETWORK_DISCONNECT_DISCONNECT_BY_USER") == KickKind.Quit);
Check("Real: mapa local a fechar não é kick", Cs2Console.Classify("10/27 22:18:20 [Server] Disconnect client 'Acc1' from server: NETWORK_DISCONNECT_SHUTDOWN (Server shutdown)") == KickKind.Quit && Cs2Console.Classify("10/27 22:18:20 [Client] Disconnecting from server: NETWORK_DISCONNECT_LOOPDEACTIVATE") == KickKind.MapChange);
Check("Real: HOSTSTATE_IDLE não é kick", Cs2Console.Classify("10/27 22:46:27 [Client] Disconnecting from server: NETWORK_DISCONNECT_REQUEST_HOSTSTATE_IDLE") == KickKind.Quit);
Check("Real: servidor lido do Connected to", Cs2Console.ConnectedServer("10/27 22:49:23 [Client] CL:  Connected to '203.0.113.44:60004'") == "203.0.113.44:60004" && Cs2Console.ConnectedServer("[Client] CL:  Connected to 'loopback:1'") == null);

// alpha.4: marcas de jogadores (o A2S só dá nomes)
Check("Mesmo nome, maiúsculas e espaços", PlayerMatch.SameName("  Kestrel   x ", "kestrel x"));
Check("Nomes diferentes", !PlayerMatch.SameName("kestrel", "kestrel2") && !PlayerMatch.SameName("", "") && !PlayerMatch.SameName(null, "a"));
Check("SteamID64", PlayerMatch.ParseProfile(" 76561197960287930 ") == ("76561197960287930", null));
Check("Link /profiles/", PlayerMatch.ParseProfile("https://steamcommunity.com/profiles/76561197960287930/") == ("76561197960287930", null));
Check("Link /id/", PlayerMatch.ParseProfile("steamcommunity.com/id/gabelogannewell") == (null, "gabelogannewell"));
Check("Nome de URL sozinho", PlayerMatch.ParseProfile("gabelogannewell") == (null, "gabelogannewell"));
Check("Lixo não é perfil", PlayerMatch.ParseProfile("https://example.com/x") == (null, null) && PlayerMatch.ParseProfile("") == (null, null) && PlayerMatch.ParseProfile("12345") == (null, null));
Check("Servidor do perfil", PlayerMatch.ServerKey("203.0.113.10:27015") == "203.0.113.10:27015" && PlayerMatch.ServerKey("[A:1:2:3]") == null && PlayerMatch.ServerKey(null) == null);
var flag = new SRT.PlayerFlag { Name = "kestrel", Persona = "kestrel_new" };
Check("Marca pelo nome antigo e pelo atual", flag.Matches("Kestrel") && flag.Matches("kestrel_new") && !flag.Matches("orbit"));
try
{
    Env("Link /id/ resolvido sem chave", await Steam.ResolveProfile("https://steamcommunity.com/id/gabelogannewell", null) == "76561197960287930");
    var sum = await Steam.FetchSummaries(new[] { "76561197960287930" }, null);
    Env("Nome atual do perfil sem chave", sum.TryGetValue("76561197960287930", out var x) && !string.IsNullOrWhiteSpace(x.Persona), x?.Persona ?? "");
}
catch (Exception ex) { Env("Perfis por link", false, ex.Message); }

// alpha.4: um ban numa rede conta nos servidores todos dessa rede
Check("Etiqueta EXAMPLE", ServerNetwork.Tag("[EU] EXAMPLE.GG • Competitive #5 • [ONLY MIRAGE]") == "EXAMPLE.GG", ServerNetwork.Tag("[EU] EXAMPLE.GG • Competitive #5 • [ONLY MIRAGE]") ?? "null");
Check("Etiqueta Other Clan", ServerNetwork.Tag("OTHER CLAN | Retakes #2") == "OTHER CLAN" && ServerNetwork.Tag("[EU] Other Clan 3 - AWP") == "OTHER CLAN");
Check("Sem etiqueta clara", ServerNetwork.Tag("#1") == null && ServerNetwork.Tag(null) == null && ServerNetwork.Tag("") == null);
Check("Mesma rede pelo IP (nomes ainda desconhecidos)", ServerNetwork.Same("203.0.113.37:27005", null, null, "203.0.113.37:27001", null, null));
Check("Mesma rede pelo nome", ServerNetwork.Same("203.0.113.37:27005", "[EU] EXAMPLE.GG • Competitive #5", null, "203.0.113.44:60004", "[EU] EXAMPLE.GG • Retakes #1", null));
Check("Redes diferentes", !ServerNetwork.Same("203.0.113.37:27005", "[EU] EXAMPLE.GG • Competitive #5", null, "203.0.113.10:27015", "OTHER CLAN | Retakes", null));

// Redes de servidores sem falsos positivos
Check("Etiqueta genérica 'Mirage 24/7 | FastDL' dá null", ServerNetwork.Tag("Mirage 24/7 | FastDL") == null, ServerNetwork.Tag("Mirage 24/7 | FastDL") ?? "null");
Check("Etiquetas genéricas: Retakes, AWP DM", ServerNetwork.Tag("Retakes #3") == null && ServerNetwork.Tag("AWP DM | 128 tick") == null);
Check("Etiqueta com 24/7 no fim", ServerNetwork.Tag("OTHER CLAN 24/7 | Mirage") == "OTHER CLAN", ServerNetwork.Tag("OTHER CLAN 24/7 | Mirage") ?? "null");
Check("Redes explícitas iguais contam", ServerNetwork.Same("203.0.113.10:27015", "Retakes #1", "Example", "198.51.100.7:27015", "Mirage 24/7", "EXAMPLE"));
Check("Redes explícitas diferentes não contam", !ServerNetwork.Same("203.0.113.10:27015", "[EU] EXAMPLE.GG • Retakes", "Example", "203.0.113.10:27016", "[EU] EXAMPLE.GG • DM", "Outra"));
Check("IP igual com nomes conhecidos e etiquetas diferentes não conta", !ServerNetwork.Same("203.0.113.10:27015", "OTHER CLAN | Retakes", null, "203.0.113.10:27016", "EXAMPLE.GG • DM", null));
Check("IP igual com nomes genéricos conhecidos não conta", !ServerNetwork.Same("203.0.113.10:27015", "Retakes #1", null, "203.0.113.10:27016", "Retakes #2", null));
Check("Rede à mão contra etiqueta do nome", ServerNetwork.Same("203.0.113.10:27015", "Retakes #1", "example.gg", "198.51.100.7:27015", "[EU] EXAMPLE.GG • Competitive #5", null));

// Hotkeys sem Ctrl+Alt (AltGr) e configuráveis
Check("Hotkey Ctrl+Shift+F9 lida", Hotkey.TryParse("Ctrl+Shift+F9", out var hm, out var hv) && hm == (Hotkey.MOD_CONTROL | Hotkey.MOD_SHIFT) && hv == 0x78, $"mods {hm} vk 0x{hv:X}");
Check("Hotkey Ctrl+Alt+Q recusada (AltGr)", !Hotkey.TryParse("Ctrl+Alt+Q", out _, out _));
Check("Hotkey F9 sozinha recusada", !Hotkey.TryParse("F9", out _, out _));
Check("Hotkey Shift+Q recusada, Shift+F10 aceite", !Hotkey.TryParse("Shift+Q", out _, out _) && Hotkey.TryParse("Shift+F10", out _, out _));
Check("Hotkey: lixo recusado", !Hotkey.TryParse("", out _, out _) && !Hotkey.TryParse(null, out _, out _) && !Hotkey.TryParse("Ctrl+Banana", out _, out _) && !Hotkey.TryParse("Ctrl+Ctrl+F9", out _, out _));
var hf = Hotkey.Format(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift, System.Windows.Input.Key.F10);
Check("Hotkey: Format e TryParse dão a volta", hf == "Ctrl+Shift+F10" && Hotkey.TryParse(hf, out _, out _), hf);
Check("Hotkeys por defeito válidas", Hotkey.TryParse(SRT.Settings.DefaultHotkeySwitch, out _, out _) && Hotkey.TryParse(SRT.Settings.DefaultHotkeyRejoin, out _, out _));

// VAC e Steam não são kick
Check("VAC: KICKED_VACNETABNORMALBEHAVIOR", Cs2Console.Classify("10/29 21:03:11 [Client] Disconnected from server: NETWORK_DISCONNECT_KICKED_VACNETABNORMALBEHAVIOR") == KickKind.Steam,
    Cs2Console.Classify("10/29 21:03:11 [Client] Disconnected from server: NETWORK_DISCONNECT_KICKED_VACNETABNORMALBEHAVIOR").ToString());
Check("VAC: VACBANNED", Cs2Console.Classify("[Networking] Netchan 'server' closed unexpectedly: NETWORK_DISCONNECT_KICKED_VACBANNED") == KickKind.Steam
    && Cs2Console.Classify("[Client] Disconnected from server: NETWORK_DISCONNECT_VACBANNED") == KickKind.Steam);
// STEAM_BANNED é a lista de bans do servidor (caso real, 203.0.113.37, depois de um KICKBANADDED na mesma comunidade)
Check("Servidor: STEAM_BANNED é ban do servidor", Cs2Console.Classify("10/28 15:53:27 [Client] Disconnected from server: NETWORK_DISCONNECT_STEAM_BANNED") == KickKind.Ban);
Check("Steam: STEAM_LOGON continua a ser do Steam", Cs2Console.Classify("[Client] Disconnected from server: NETWORK_DISCONNECT_STEAM_AUTHINVALID") == KickKind.Steam);
Check("No Steam logon continua ignorado", Cs2Console.Classify("[Client] Disconnected from server: NETWORK_DISCONNECT_KICKED_NOSTEAMLOGIN") == KickKind.None
    && Cs2Console.Classify("[Client] Disconnected from server: NETWORK_DISCONNECT_STEAM_LOGON") == KickKind.None);
Check("Ban do servidor continua ban", Cs2Console.Classify("[Client] Disconnected from server: NETWORK_DISCONNECT_KICKBANADDED") == KickKind.Ban);

// loginusers.vdf só é reescrito se der a volta igual
if (lu != null && File.Exists(lu)) Check("VDF RoundTrips no loginusers real", VdfNode.RoundTrips(File.ReadAllText(lu)));
Check("VDF RoundTrips num texto normal", VdfNode.RoundTrips("\"users\"\n{\n\t\"765\"\n\t{\n\t\t\"AccountName\"\t\t\"a\\\"b\"\n\t}\n}\n"));
Check("VDF RoundTrips falso com #include", !VdfNode.RoundTrips("#include \"outro.vdf\"\n\"users\"\n{\n}\n"));
Check("VDF RoundTrips falso com condição [$WIN32]", !VdfNode.RoundTrips("\"users\"\n{\n\t\"a\"\t\"1\" [$WIN32]\n}\n"));
Check("VDF RoundTrips falso com chaveta a mais", !VdfNode.RoundTrips("\"users\"\n{\n}\n}\n\"outro\"\t\"1\"\n"));
Check("VDF RoundTrips falso com escape que se perderia", !VdfNode.RoundTrips("\"users\"\n{\n\t\"PersonaName\"\t\"a\\nb\"\n}\n"));

// Docks USB não passam por telemóvel
Check("Dock ASIX não é telemóvel", !Net.LooksLikePhone("ASIX USB 3.0 to Gigabit Ethernet Adapter") && Net.LooksLikeUsbNet("ASIX USB 3.0 to Gigabit Ethernet Adapter"));
Check("Realtek USB GbE é rede USB", !Net.LooksLikePhone("Realtek USB GbE Family Controller") && Net.LooksLikeUsbNet("Realtek USB GbE Family Controller"));
Check("RNDIS do Android é telemóvel", Net.LooksLikePhone("Remote NDIS based Internet Sharing Device") && !Net.LooksLikeUsbNet("Remote NDIS based Internet Sharing Device"));
Check("iPhone é telemóvel", Net.LooksLikePhone("Apple Mobile Device Ethernet"));
Check("Placa de rede normal não é nenhum", !Net.LooksLikePhone("Intel(R) Ethernet Connection (7) I219-V") && !Net.LooksLikeUsbNet("Intel(R) Ethernet Connection (7) I219-V"));
var dock = new Adapter { Index = 7, Name = "Ethernet 3", Description = "ASIX USB 3.0 to Gigabit Ethernet Adapter", Id = "{dock}", Up = true, LocalIp = "192.168.1.20", Gateway = "192.168.1.1", IsUsbNet = true };
Check("Automático não escolhe o dock", Net.PickEgress(new List<Adapter> { dock }, null, null) == null && dock.Kind == "USB network");
Check("Dock escolhido à mão conta", Net.PickEgress(new List<Adapter> { dock }, "{dock}", null) == dock);

// Regra de IPv6 do modo Whole PC, só leitura
Check("IPv6 todo coberto (intervalo)", Firewall.CoversAllIpv6(V6) && Firewall.CoversAllIpv6("10.0.0.1," + V6));
Check("IPv6 todo coberto (::/0)", Firewall.CoversAllIpv6("::/0"));
Check("IPv6 parcial não cobre", !Firewall.CoversAllIpv6("fe80::-fe80::ffff") && !Firewall.CoversAllIpv6("*") && !Firewall.CoversAllIpv6(null));

// Tamanho do exe na release
var relSized = Updater.PickLatest("""
[{"tag_name":"v0.1.0-beta.1","draft":false,"html_url":"https://github.com/Sepd0x/cs2-ip-changer/releases/tag/v0.1.0-beta.1",
  "assets":[{"name":"CS2IPChanger.exe","size":69206016,"browser_download_url":"https://github.com/Sepd0x/cs2-ip-changer/releases/download/v0.1.0-beta.1/CS2IPChanger.exe"}]}]
""");
Check("Tamanho do exe lido da release", relSized?.Size == 69206016, relSized?.Size.ToString());

// Export diagnostics da build pública, sem chave nem IP de casa
var rDir = Path.Combine(Path.GetTempPath(), "srt-teste-report");
Directory.CreateDirectory(rDir);
var rZip = Report.Export("agora: casa 198.51.100.77 e outro 198.51.100.770", "{\"x\":1}", Steam.InstallDir(), null, new[] { "198.51.100.77" }, rDir);
using (var z = System.IO.Compression.ZipFile.OpenRead(rZip))
{
    var names = z.Entries.Select(e => e.FullName).ToList();
    Check("Report: now.txt e settings.json", names.Contains("now.txt") && names.Contains("settings.json"), string.Join(", ", names));
    var nowText = new StreamReader(z.GetEntry("now.txt").Open()).ReadToEnd();
    Check("Report: IP de casa tapado (e só ele)", !nowText.Contains("198.51.100.77 ") && nowText.Contains("home-ip") && nowText.Contains("198.51.100.770"), nowText);
    var conn = z.GetEntry("steam/connection_log.txt");
    if (conn != null) Check("Report: IP externo do Steam tapado", !System.Text.RegularExpressions.Regex.IsMatch(new StreamReader(conn.Open()).ReadToEnd(), @"external address = '[0-9a-f:.]+'"));
}

// O ipwho.is responde por HTTPS (precisa de rede)
try
{
    var info = await Net.Lookup("1.1.1.1", Net.BestInterface("1.1.1.1"));   // pela ligação que o Windows usa (G5)
    Env("Operadora por HTTPS (ipwho.is)", info?.Isp != null, info?.Short ?? "sem resposta");
}
catch (Exception ex) { Env("Operadora por HTTPS (ipwho.is)", false, ex.Message); }

// alpha.4: Open with CS2 só aceita .exe que existem, nunca o CS2, o Steam nem a app
var notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
Env("Notepad pode abrir", ShellLaunch.IsLaunchable(notepad, out _));
Check("Não .exe", !ShellLaunch.IsLaunchable(Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts"), out var w1), w1);
Check("Ficheiro que não existe", !ShellLaunch.IsLaunchable(@"C:\nao\existe.exe", out var w2), w2);
Check("Caminho relativo", !ShellLaunch.IsLaunchable("notepad.exe", out var w3), w3);
Check("Nunca o CS2 nem o Steam", !ShellLaunch.IsLaunchable(Path.Combine(Path.GetTempPath(), "cs2.exe"), out _) || !File.Exists(Path.Combine(Path.GetTempPath(), "cs2.exe")));
Check("Open recusa o que não existe", ShellLaunch.Open(@"C:\nao\existe.exe") != null);
// "--shell": abre mesmo o Bloco de Notas pela shell (só à mão, abre uma janela)
if (args.Contains("--shell")) Check("Aberto pela shell", ShellLaunch.Open(notepad) == null);

// alpha.4: sons dos comandos (WAV embutidos no exe; desde 6 dez. feitos pelo tools/tones.mjs)
foreach (var k in Enum.GetValues<Tones.Kind>())
{
    var wav = Tones.Make(k);
    var ok = wav.Length > 44 && System.Text.Encoding.ASCII.GetString(wav, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(wav, 8, 4) == "WAVE"
        && BitConverter.ToInt16(wav, 20) == 1 && BitConverter.ToInt16(wav, 22) == 1 && BitConverter.ToInt32(wav, 24) == 44100 && BitConverter.ToInt16(wav, 34) == 16;
    Check($"Som {k}: WAV PCM 16-bit mono 44.1 kHz", ok, $"{wav.Length} bytes");
}
// "--sons": toca os sons todos (só à mão)
if (args.Contains("--sons")) foreach (var k in Enum.GetValues<Tones.Kind>()) { Tones.Play(k); Thread.Sleep(900); }

// A2S com servidor falso no loopback: desafio, uma resposta repetida que chega atrasada à pergunta seguinte, lista partida em 2 pacotes
{
    using var srv = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
    var port = ((System.Net.IPEndPoint)srv.Client.LocalEndPoint!).Port;
    byte[] Pkt(params byte[][] parts) => parts.SelectMany(x => x).ToArray();
    byte[] Str(string t) => System.Text.Encoding.UTF8.GetBytes(t + "\0");
    byte[] FF = { 0xFF, 0xFF, 0xFF, 0xFF };
    var info = Pkt(FF, new byte[] { 0x49, 17 }, Str("HvH teste"), Str("de_mirage"), Str("csgo"), Str("CS2"), new byte[] { 0xDA, 0x02, 3, 32, 0 });
    var players = new List<byte>(FF) { 0x44, 3 };
    foreach (var (n, sc) in new[] { ("alfa", 10), ("bravo com um nome comprido", 30), ("charlie", 20) })
    { players.Add(0); players.AddRange(Str(n)); players.AddRange(BitConverter.GetBytes(sc)); players.AddRange(BitConverter.GetBytes(60f)); }
    var half = players.Count / 2;
    byte[] Part(int number, IEnumerable<byte> payload) =>
        Pkt(new byte[] { 0xFE, 0xFF, 0xFF, 0xFF }, BitConverter.GetBytes(7), new byte[] { 2, (byte)number }, BitConverter.GetBytes((short)1248), payload.ToArray());
    var fakeA2s = Task.Run(async () =>
    {
        for (var i = 0; i < 4; i++)
        {
            var r = await srv.ReceiveAsync();
            var b = r.Buffer;
            if (b[4] == 0x54 && b.Length == 25) await srv.SendAsync(Pkt(FF, new byte[] { 0x41, 1, 2, 3, 4 }), r.RemoteEndPoint);
            else if (b[4] == 0x54) { await srv.SendAsync(info, r.RemoteEndPoint); await srv.SendAsync(info, r.RemoteEndPoint); }
            else if (b[4] == 0x55 && b.Skip(5).SequenceEqual(FF)) await srv.SendAsync(Pkt(FF, new byte[] { 0x41, 5, 6, 7, 8 }), r.RemoteEndPoint);
            else if (b[4] == 0x55) { await srv.SendAsync(Part(1, players.Skip(half)), r.RemoteEndPoint); await srv.SendAsync(Part(0, players.Take(half)), r.RemoteEndPoint); }
        }
    });
    try
    {
        var q = await A2S.Query("127.0.0.1", port, "127.0.0.1", 1500);
        Check("A2S: info depois do desafio", q.Name == "HvH teste" && q.Players == 3 && q.MaxPlayers == 32, $"{q.Name} {q.Players}/{q.MaxPlayers}");
        Check("A2S: lista partida em 2 pacotes, fora de ordem, com uma resposta atrasada pelo meio", q.PlayerList?.Count == 3 && q.PlayerList[0].Name == "bravo com um nome comprido",
            q.PlayerList == null ? "nula" : string.Join(", ", q.PlayerList.Select(x => x.Name)));
    }
    catch (Exception ex) { Check("A2S com servidor falso", false, ex.Message); }
    Check("A2S: pacote partido comprimido é recusado",
        A2S.Split(Pkt(new byte[] { 0xFE, 0xFF, 0xFF, 0xFF }, BitConverter.GetBytes(unchecked((int)0x80000007)), new byte[] { 2, 0, 0, 0, 1 })) == null);
}

// Qualidade da ligação do telemóvel (níveis e a regra das duas medições)
{
    LinkQuality Q(int avg, int jit, int lost = 0, string net = "4G") => new(8, lost, avg, jit, net);
    Check("Qualidade: boa", Q(45, 6).Level == QualityLevel.Good);
    Check("Qualidade: razoável por jitter", Q(45, 25).Level == QualityLevel.Fair);
    Check("Qualidade: razoável com 1 perda", Q(45, 6, 1).Level == QualityLevel.Fair);
    Check("Qualidade: fraca por ping", Q(160, 6).Level == QualityLevel.Bad);
    Check("Qualidade: fraca por perdas (2 em 8)", Q(45, 6, 2).Level == QualityLevel.Bad);
    Check("Qualidade: fraca em 3G mesmo com bom ping", Q(45, 6, 0, "3G").Level == QualityLevel.Bad);
    Check("Qualidade: sem resposta é fraca", new LinkQuality(8, 8, 0, 0, "4G").Level == QualityLevel.Bad);
    Check("Regra: uma má sozinha não chega", Quality.Settled(new[] { Q(45, 6), Q(200, 60) }, QualityLevel.Good) == QualityLevel.Good);
    Check("Regra: duas más seguidas é fraca", Quality.Settled(new[] { Q(200, 60), Q(200, 60) }, QualityLevel.Good) == QualityLevel.Bad);
    Check("Regra: sai de fraca só com duas boas", Quality.Settled(new[] { Q(200, 60), Q(45, 6) }, QualityLevel.Bad) == QualityLevel.Bad
        && Quality.Settled(new[] { Q(45, 6), Q(45, 6) }, QualityLevel.Bad) == QualityLevel.Good);
    Check("Regra: 1.ª medição má não decide", Quality.Settled(new[] { Q(200, 60) }, QualityLevel.Unknown) == QualityLevel.Unknown);
}

// Kicks e bans que ficavam por marcar, e o servidor que não responde
Check("Timeout: TIMEDOUT é sem resposta", Cs2Console.Classify("10/28 17:02:11 [Client] Disconnected from server: NETWORK_DISCONNECT_TIMEDOUT") == KickKind.NoAnswer);
Check("Timeout: pedido de ligação sem resposta", Cs2Console.Classify("[Client] Disconnected from server: NETWORK_DISCONNECT_CONNECT_REQUEST_TIMEDOUT") == KickKind.NoAnswer);
Check("Timeout: 'Connection failed after 4 retries' só como linha inteira do motor", Cs2Console.Classify("[Client] Connection failed after 4 retries.") == KickKind.NoAnswer
    && Cs2Console.Classify("[VIP] Bob: Connection failed after 4 retries.") == KickKind.None && Cs2Console.Classify("Connection failed after 4 retries.") == KickKind.None);
Check("Sair pelo menu não é nada", Cs2Console.Classify("[Client] Disconnected from server: NETWORK_DISCONNECT_DISCONNECT_BY_USER") == KickKind.Quit);
Check("Mudança de mapa não é nada", Cs2Console.Classify("[Client] Disconnecting from server: NETWORK_DISCONNECT_LOOPDEACTIVATE") == KickKind.MapChange);
Check("Sign-on lido da linha real", Cs2Console.SignOnState("10/28 14:56:43 [Client] Disconnection during connection phase. Sign-on state: 6 (SIGNONSTATE_FULL). Disconnect reason: NETWORK_DISCONNECT_KICKBANADDED.") == 6
    && Cs2Console.SignOnState("[Client] Disconnected from server: NETWORK_DISCONNECT_KICKED") == null);
Check("O mais forte: ban ganha a kick", Cs2Console.Stronger(KickKind.Kick, KickKind.Ban) == KickKind.Ban && Cs2Console.Stronger(KickKind.Ban, KickKind.Kick) == KickKind.Ban);
Check("O mais forte: kick ganha a timeout", Cs2Console.Stronger(KickKind.NoAnswer, KickKind.Kick) == KickKind.Kick);

// O servidor atual muda também para o menu e relays; "No Steam logon" é dito; queda e login no mesmo segundo
Check("Ligação ao menu é linha de ligação", Cs2Console.IsConnectLine("10/28 16:26:59 [Client] CL:  Connected to 'loopback:1'") && Cs2Console.ConnectedServer("[Client] CL:  Connected to 'loopback:1'") == null);
Check("Ligação a relay da Valve é linha de ligação", Cs2Console.IsConnectLine("[Client] CL:  Connected to '=[A:1:123456:7890]:0'"));
Check("Ligação a servidor dá o IP", Cs2Console.ConnectedServer("10/28 15:54:33 [Client] CL:  Connected to '203.0.113.37:27010'") == "203.0.113.37:27010");
Check("No Steam logon é reconhecido", Cs2Console.IsNoSteamLogon("[Client] Disconnecting from server: NETWORK_DISCONNECT_KICKED_NOSTEAMLOGIN") && Cs2Console.IsNoSteamLogon("[Client] Disconnected from server: NETWORK_DISCONNECT_STEAM_LOGON"));
Check("No Steam logon no chat não conta", !Cs2Console.IsNoSteamLogon("[ALL] Bob: no steam logon again lol"));
{
    var f = Path.Combine(Path.GetTempPath(), $"srt-steamlog-{Guid.NewGuid():N}.txt");
    File.WriteAllText(f, "[2026-10-28 15:00:00] [0,0] RecvMsgClientLogOnResponse() : processing complete" + "\n");
    var w = new SteamLogWatcher();
    w.Poll(f);
    File.AppendAllText(f, "[2026-10-28 15:53:50] [0,0] ConnectionDisconnected('I/O Operation Failed')" + "\n"
        + "[2026-10-28 15:53:50] [0,0] RecvMsgClientLogOnResponse() : processing complete" + "\n");
    w.Poll(f);
    Check("Steam: queda e login no mesmo segundo acaba online", w.Online == true);
    File.AppendAllText(f, "[2026-10-28 15:54:10] [0,0] ConnectionDisconnected('I/O Operation Failed')" + "\n");
    w.Poll(f);
    Check("Steam: queda depois do login fica offline", w.Online == false);
    try { File.Delete(f); } catch { }
}

// Build de gravação: o filtro do ecrã e o do Export diagnostics
{
    var words = new[] { "nightfall", "Telefonica Germany", "Berlin" };
    Check("Gravação: IP com porta", Rec.Scrub("connect 203.0.113.37:27015 ok") == "connect ••• ok", Rec.Scrub("connect 203.0.113.37:27015 ok"));
    Check("Gravação: IP meio tapado e gama", Rec.Scrub("198.51.•••.••• e 10.71.0.0/16") == "••• e •••", Rec.Scrub("198.51.•••.••• e 10.71.0.0/16"));
    Check("Gravação: horas e versões ficam", Rec.Scrub("22:57:01 v0.1.0-beta.3 1:14") == "22:57:01 v0.1.0-beta.3 1:14", Rec.Scrub("22:57:01 v0.1.0-beta.3 1:14"));
    Check("Gravação: IPv6 e MAC", Rec.Scrub("fe80::1c2d%12 e 2001:db8::1 e AA-BB-CC-DD-EE-FF") == "••• e ••• e •••", Rec.Scrub("fe80::1c2d%12 e 2001:db8::1 e AA-BB-CC-DD-EE-FF"));
    Check("Gravação: SteamIDs", Rec.Scrub("76561198000000042 [U:1:39734314] STEAM_1:0:123") == "••• ••• •••", Rec.Scrub("76561198000000042 [U:1:39734314] STEAM_1:0:123"));
    Check("Gravação: utilizador do Windows no caminho", Rec.Scrub(@"C:\Users\Someone\Desktop\x.zip") == @"C:\Users\•••\Desktop\x.zip", Rec.Scrub(@"C:\Users\Someone\Desktop\x.zip"));
    Check("Gravação: palavras pessoais, sem partir outras", Rec.Scrub("Nightfall · Telefonica Germany · Berlin · nightfallen", words) == "••• · ••• · ••• · nightfallen", Rec.Scrub("Nightfall · Telefonica Germany · Berlin · nightfallen", words));
    Check("Diagnostics: IDs e nomes saem, IPs ficam", Rec.ScrubIds("nightfall 76561198000000042 em 203.0.113.37:27015", Rec.WordRegex(words)) == "(hidden) (hidden) em 203.0.113.37:27015");
    Check("Normal: a gravação está desligada", !Rec.On);
}

// Atualizações assinadas: vetor feito pelo Node (crypto.sign, a mesma conta do tools/release-key.mjs) com uma chave de usar e deitar fora
{
    const string spki = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE8n0/sCMZ+YIMKwH+sal+4JVe6mnEejn2UCJarJebovmB9pNFjNJ/XBFl/HNI26H8VPlo8PcTP1RiXZfFwyMc7w==";
    const string sig = "MEUCIQDy5ppbp7adhqmgCALcln0C9hVnoKi0PFA15kKMHZqvyQIgLYqzp8jjG03pnpW5BAFxdw2bTGe+Uw/P+hXW8dPUkmM=";
    var shaFile = System.Text.Encoding.UTF8.GetBytes(new string('a', 64) + "  CS2IPChanger.exe\n");
    Check("Assinatura do Node aceite", Updater.SignedByProject("v0.1.0-beta.4", shaFile, sig + "\n", spki));
    Check("Assinatura de outra versão recusada", !Updater.SignedByProject("0.1.0-beta.5", shaFile, sig, spki));
    var tampered = (byte[])shaFile.Clone(); tampered[0] = (byte)'b';
    Check("Assinatura de outro .sha256 recusada", !Updater.SignedByProject("0.1.0-beta.4", tampered, sig, spki));
    Check("Sem chave nada é aceite", !Updater.SignedByProject("0.1.0-beta.4", shaFile, sig, ""));
    Check("Assinatura lixo recusada", !Updater.SignedByProject("0.1.0-beta.4", shaFile, "lixo", spki));
    var relSig = Updater.PickLatest("""
    [{"tag_name":"v0.1.0-beta.4","draft":false,"html_url":"https://github.com/Sepd0x/cs2-ip-changer/releases/tag/v0.1.0-beta.4",
      "assets":[{"name":"CS2IPChanger.exe","browser_download_url":"https://github.com/Sepd0x/cs2-ip-changer/releases/download/v0.1.0-beta.4/CS2IPChanger.exe"},
                {"name":"CS2IPChanger.exe.sha256.sig","browser_download_url":"https://github.com/Sepd0x/cs2-ip-changer/releases/download/v0.1.0-beta.4/CS2IPChanger.exe.sha256.sig"},
                {"name":"CS2IPChanger.exe.sha256.sig","browser_download_url":"https://evil.example/x.sig"}]}]
    """);
    Check(".sig da release lido", relSig?.SigUrl == "https://github.com/Sepd0x/cs2-ip-changer/releases/download/v0.1.0-beta.4/CS2IPChanger.exe.sha256.sig", relSig?.SigUrl);
    // Sem a chave pública no código, as atualizações não instalam: não sai release sem ela (node tools/release-key.mjs new)
    Check("Chave pública das atualizações no código", Updater.PublicKey.Length > 0);
}

if (Partes.Pedida(args)) return await Partes.Depois(args, Check, Env, () => fails);
// Regions: ver RegionTests.cs
RegionTests.Run(Check, Env);
// Relays da Valve só com endereços da internet (RelaysPublicosTests.cs)
RelaysPublicosTests.Run((n, ok, d) => Check(n, ok, d));
// Configs do CS2 entre contas (pastas temporárias, nunca o Steam deste PC)
ConfigTests.Run((n, ok, d) => Check(n, ok, d), (n, ok, d) => Env(n, ok, d));
// O SHA das definições de uma config, que fica no state.json (SettingsShaTests.cs; "--settings-sha")
SettingsShaTests.Run(Check);
// Uma cópia de configs cortada a meio: a conta fica marcada e não passa às outras (CortesConfigsTests.cs; "--configs-cortes")
CortesConfigsTests.Run(Check);
// Saídas do CS2: 0x103 (ainda a correr) não é saída, uma linha por saída (SaidasCs2Tests.cs)
SaidasCs2Tests.Run(Check);
// Página Profiles (ProfileTests.cs): sem rede, Steam falso
await ProfileTests.Run(Check, Env);
// O núcleo (CoreTests.cs)
CoreTests.Run(Check);
// Segurança: DLLs, chave da API, instalador, links e junções, ADB (SecurityTests.cs)
SecurityTests.Run(Check);
// Phone setup e modo sem telemóvel (PhoneTests.cs), e o "<continente> only" das Regiões
PhoneTests.Run(Check);
RegionTests.Continent(Check);
// Endurecimento (AuditTests.cs) e viver em segundo plano (BackgroundTests.cs)
AuditTests.Run(Check);
BackgroundTests.Run(Check);
// Kicks e bans por tipo, só em comunitários; estatísticas ao fechar (Part4Tests.cs)
Part4Tests.Run(Check);
// Remover sem passos à mão, as duas escolhas, Aplicações instaladas (Part5Tests.cs)
Part5Tests.Run(Check);
// Mapa de calor, cliques de raiva, idade em bandas (Beta9Tests.cs)
Beta9Tests.Run(Check);
// Contas novas, nomes do Steam, proteção ligada só quando a ligas (Beta10Tests.cs)
Beta10Tests.Run(Check);
// Turn on, auto-join, perguntas com saída, o IP e as opções de arranque do CS2 (Beta11Tests.cs)
Beta11Tests.Run(Check);
// Phone setup passo a passo, menus por marca, contador phone_left_, Checks, VPN, What the app changed, updates sem
// o limite da API, Install sem programas do SRT_Dados antigo (Beta11QualidadeTests.cs)
Beta11QualidadeTests.Run(Check);
// Quando a telemetria envia, a ligação, as regiões, os limites e o corpo do teste do Worker (TelemetryTests.cs)
TelemetryTests.Run(Check);
// Settings > Use the app with protection off, com aviso ao ligar (SemProtecaoTests.cs)
SemProtecaoTests.Run(Check);
// Nenhum nome de utilizador do Windows nos ficheiros do git, a tarefa de Start with Windows (Seguranca1106Tests.cs)
Seguranca1106Tests.Run(Check);
// Start with Windows sem o ambiente do utilizador: a tarefa corre como SYSTEM e a app arranca sem as variáveis do .NET (ArranqueComWindowsTests.cs)
await ArranqueComWindowsTests.Run(Check);
// O que podia partir com a separação do código (Untangle1106Tests.cs)
Untangle1106Tests.Run(Check);
// A separação do código, testes de comportamento (Untangle12Tests.cs)
await Untangle12Tests.Run(Check);
// Numeração das versões (csproj, CHANGELOG, notas da release) (VersaoTests.cs)
VersaoTests.Run(Check);
// O aviso das estatísticas curto, com quem guarda e por quanto tempo, e a lista inteira em See the full list (AvisoTests.cs)
AvisoTests.Run(Check);
// Sistema de design: as cores da app no site, na dashboard e no README, e as capturas da versão de agora (DesignSyncTests.cs)
DesignSyncTests.Run(Check);
// O mesmo controlo com o mesmo aspeto em toda a app: caixas, rádios, campos, menus, botões, cápsulas, desligado (ConsistenciaVisualTests.cs)
ConsistenciaVisualTests.Run(Check);
// A organização da app segue docs/DESIGN.md > App layout (OrganizacaoTests.cs)
OrganizacaoTests.Run(Check);
// O logo é o mesmo no ícone da app, no favicon, no README, no site, no canto da janela e no cartão (LogoTests.cs)
LogoTests.Run(Check);
// Aviso vermelho com a opção sem proteção, nome do botão com o rejoin, Show/Hide hidden,
// nomes do Steam sem invisíveis, Log certo com a proteção desligada (Ronda2Tests.cs)
Ronda2Tests.Run(Check);
// A app inteira, uma área por ficheiro (RevisaoA a RevisaoHTests.cs)
RevisaoATests.Run(Check);
RevisaoBTests.Run(Check);
RevisaoCTests.Run(Check);
RevisaoDTests.Run(Check);
await RevisaoETests.Run(Check);
RevisaoFTests.Run(Check);
await RevisaoGTests.Run(Check);
RevisaoHTests.Run(Check);
CanaisTests.Run(Check);
// App e telemetria: jogadores, miras, zip de diagnóstico, dashboard e mapa de calor
Beta13AppTests.Run(Check);
Beta13TelemetriaTests.Run(Check);
Estatisticas1_0Tests.Run(Check);
// O iPhone por cabo: driver da Apple, Change IP que espera, Log sem ruído (IphoneNov9Tests.cs)
await IphoneNov9Tests.Run(Check);
// Login, tethering que a app não via, IP já banido, cooldown (Feedback9NovTests.cs)
Feedback9NovTests.Run(Check);
// A contagem da dashboard com os dados reais: join só num servidor, o iPhone conta como o Android, partidas em casa,
// minutos do sinal ao vivo e os PCs de desenvolvimento (Dashboard10NovTests.cs)
Dashboard10NovTests.Run(Check);
// O sinal ao vivo de 15 em 15 minutos, com os minutos contados de 5 em 5 como antes (SinalVivo15Tests.cs)
SinalVivo15Tests.Run(Check);
// Onboarding: ADB pelo Phone setup, cabo, depuração por marca, visita guiada, nota em Regions (OnboardingTests.cs)
OnboardingTests.Run(Check);
// Idiomas da app (LocTests.cs)
LocTests.Run(Check);
// A app em turco (TurcoTests.cs)
TurcoTests.Run(Check);
// Rede e proteção: "Protected" com o IP de casa, crash em Whole PC, nome das regras com migração (Rede15NovTests.cs)
await Rede15NovTests.Run(Check);
// Rede pelo broker: tudo o que muda a rede passa pelo INetworkBroker, ler fica direto; o diário de recuperação (NetworkBrokerTests.cs)
await NetworkBrokerTests.Run(Check);
// Textos, idiomas e repo: palavras sem tradução, nomes privados fora do repo, docs que não batem, SMOKE, .gitattributes, avisos de terceiros (Textos15NovTests.cs)
Textos15NovTests.Run(Check);
// Repo público: nada do dono, de AIs, de pacotes do plano, de caminhos deste PC nem IPv4 públicos fora da lista (RepoPublicoTests.cs)
RepoPublicoTests.Run(Check);
// Comandos para a app aberta (--cmd) e a Jump List: regras e ataques pelo pipe (ComandosTests.cs)
ComandosTests.Run(Check);
// Usabilidade: as duas portas, o hotspot no passo do cabo, o botão do topo sem telemóvel, o fim do Phone setup, as
// regras de regiões com a app fechada e o tour noutras línguas (Usabilidade24NovTests.cs)
Usabilidade24NovTests.Run(Check);
// O formato regional do Windows (turco, finlandês, tailandês) não muda o que a app lê e escreve como dados (CulturaTests.cs)
CulturaTests.Run(Check);
// O primeiro arranque e o Phone setup: a página de arranque antes de a janela aparecer, o hotspot
// guardado com o PC fora dele, a lista de Wi-Fi sem direitos de administrador, os contadores com nome próprio (Correcao25NovTests.cs)
Correcao25NovTests.Run(Check);
// O mostrador da Regions: o rato num raio acende a linha da região (GuiDialTests.cs)
GuiDialTests.Run(Check);
// Configs e Profiles na versão simplificada (GuiDialV4Tests.cs)
GuiDialV4Tests.Run(Check);
// O nome novo, Pickroute; as regras CS2 IP Changer passam a antigas (PickrouteTests.cs)
PickrouteTests.Run(Check);
// A versão de testes automática no PC que joga (TesteRealTests.cs)
TesteRealTests.Run(Check);
// Servers, traduções, diálogos, contas e regiões, Connection, Configs (Criticos26NovTests.cs)
Criticos26NovTests.Run(Check);
// Proteção, Firewall, Log, atualizações e estatísticas (ProtecaoFirewallTests.cs)
ProtecaoFirewallTests.Run(Check);
// Uma regra que desaparece a meio da escrita, com as regras do Windows em memória (FirewallNaoEncontraTests.cs)
FirewallNaoEncontraTests.Run(Check);
// Mais áreas da app: XAML, textos, envio e bandeja (Auditoria26NovTests.cs)
Auditoria26NovTests.Run(Check);
// Abrir o CS2, anel de foco, Settings, Find a setting, atalhos e tamanhos (Uso27NovTests.cs)
Uso27NovTests.Run(Check);
// Confiança, atualização, relatório, Join, atalhos, durações, restore e barra lateral (SegundaPassagem27Tests.cs)
SegundaPassagem27Tests.Run(Check);
// O Smart App Control recusa o exe novo à primeira: o Update tenta outra vez sozinho (NovaTentativaTests.cs)
NovaTentativaTests.Run(Check);
// A pergunta ao Windows antes de mudar o nome ao exe (SondaArranqueTests.cs)
SondaArranqueTests.Run(Check);
// Um erro sem mensagem nunca sai em branco (ErroSemMensagemTests.cs)
ErroSemMensagemTests.Run(Check);
// O que o Update diz de cada falha, e a procura que falha com uma versão já sabida (FalhaAtualizacaoTests.cs)
FalhaAtualizacaoTests.Run(Check);
// Uma versão aceite que o Windows recusou, tentada outra vez mais tarde (TentarMaisTardeTests.cs)
TentarMaisTardeTests.Run(Check);
// O aviso de uma versão nova com a janela escondida (AvisoVersaoTests.cs)
AvisoVersaoTests.Run(Check);
// Fechar a app com o download de um update a correr (FecharDuranteDownloadTests.cs)
await FecharDuranteDownloadTests.Run(Check);
// Um antivírus a segurar o exe durante a troca (FicheiroPresoTests.cs)
FicheiroPresoTests.Run(Check);
// Quanto do update já veio, à vista em qualquer página (PercentagemDownloadTests.cs)
PercentagemDownloadTests.Run(Check);
// Um exe trocado com o .sha256 assinado verdadeiro, na descarga e até à troca (Sha256ErradoTests.cs; "--sha-errado")
Sha256ErradoTests.Run(Check);
// As travas de uma versão que se instala sem clique (AtualizarSozinhaTests.cs)
AtualizarSozinhaTests.Run(Check);
// Porque é que uma versão automática ainda não se instalou, no Log (PorqueEsperaTests.cs)
PorqueEsperaTests.Run(Check);
// Atualizar sozinha ou com clique: a escolha, a do instalador, a pergunta única e o aviso depois (AtualizacaoAutomaticaTests.cs)
AtualizacaoAutomaticaTests.Run(Check);
// Pequenos defeitos do GUI nas cinco línguas e em ecrãs pequenos, a barra lateral e os metadados do exe (Correcoes27NoiteTests.cs)
Correcoes27NoiteTests.Run(Check);
// O rename: a release sai como Pickroute.exe (Rename1Tests.cs)
Rename1Tests.Run(Check);
// As provas à vista e o restore completo (Provas28NovTests.cs; a regra exata em RegionTests.cs)
Provas28NovTests.Run(Check);
// O menu do ícone muda as regiões do CS2 (BandejaRegioesTests.cs)
BandejaRegioesTests.Run(Check);
// Regions > Test the connection, jitter e perda por região (QualidadeRegioesTests.cs)
QualidadeRegioesTests.Run(Check);
// Um interruptor por parte da app, o telemóvel desligado não pergunta nada (SoOQueUsasTests.cs)
await SoOQueUsasTests.Run(Check);
// As estatísticas: o aviso com Send stats e Don't send do mesmo peso, See what is sent, a lista campo a campo e o tr_ (EstatisticasGTests.cs)
EstatisticasGTests.Run(Check);
// Os primeiros passos contados uma vez por instalação e o pedido de estrela no centro de avisos (FunilEstrelaTests.cs)
FunilEstrelaTests.Run(Check);
// Did it work with your phone? e a ajuda do Phone setup onde mais falha (TelemoveisTests.cs)
TelemoveisTests.Run(Check);
// A procura de atualizações pelo Worker, contada por dia e canal, sem ID nem IP (ContagemUTests.cs)
ContagemUTests.Run(Check);
// Quantas apps estão abertas: um sinal a cada 30 minutos, sem ID nem IP, com a procura e a contagem ligadas (AbertasTests.cs)
AbertasTests.Run(Check);
// Nada que ligue uma pessoa ao que faz: os botões das ideias, a pasta de dados, o Discord com Hide usernames e os documentos (SemLigacoesTests.cs)
SemLigacoesTests.Run(Check);
// Closest 3 de uma ronda, a ligação da última medição, Copy diagnostics, What the app contacts, e a release só com o Pickroute.exe (ContatosVTests.cs)
ContatosVTests.Run(Check);
// Atualizações e páginas (AtualizacaoPaginasTests.cs)
AtualizacaoPaginasTests.Run(Check);
// O teste num Windows limpo: as secções das Settings por UI Automation e a procura de atualizações fora da janela (PcLimpoTests.cs)
PcLimpoTests.Run(Check);
// Partes desligadas, Closest 3, contactos e lista da Valve (Auditoria2Tests.cs)
Auditoria2Tests.Run(Check);
// Accounts, textos, Connection, mostrador, presets, Servers e rodapé (QaManualTests.cs)
QaManualTests.Run(Check);
// A janela maximizada, o zoom por degraus, a lista da Regions e os tetos de Configs e Profiles (JanelaGrandeTests.cs)
JanelaGrandeTests.Run(Check);
// Rotas do Guard, regra das regiões, bandeja e Ping under (RotasRegioesTests.cs)
RotasRegioesTests.Run(Check);
// O mapa de cliques conta pelo botão, não pela altura na página (MapaCalorTests.cs)
MapaCalorTests.Run(Check);
// O redirect com o nome novo do repo, o Check now, o Show da chave e a chave traduzida como tecla (AtualizacoesTests.cs)
AtualizacoesTests.Run(Check);
// O ping máximo do CS2 entre a permitida mais lenta e a bloqueada mais perto (RegioesPingMaximoTests.cs)
RegioesPingMaximoTests.Run(Check);
// A partida ficou nas regiões ligadas, pelo relay e pela tabela do console do CS2 (RegioesConfirmaPartidaTests.cs)
RegioesConfirmaPartidaTests.Run(Check);
// Uma região bloqueada por perto: dsto em Estocolmo, o aviso sem consola, a tabela no .zip e o ping máximo escrito no CS2 (RegioesTravaoTests.cs)
RegioesTravaoTests.Run(Check);
// O ping "via" da dica só da tabela do CS2, e o ping máximo do cs2_machine_convars (RegioesPingViaTests.cs)
RegioesPingViaTests.Run(Check);
// Play in <lugar>: só esse lugar ligado e o ping máximo entre ele e o de fora mais perto, sem esperar pelo CS2 (JogarEmTests.cs)
JogarEmTests.Run(Check);
// Regions: presets, leitura de hora a hora, bandeja e o aviso de dados (RegioesAtalhosTests.cs)
RegioesAtalhosTests.Run(Check);
// O plafond de dados móveis: avisos a 80 % e 100 %, nunca com o CS2 aberto (PlafondTests.cs)
PlafondTests.Run(Check);
// Settings e atualizações (SettingsAtualizacoesTests.cs)
SettingsAtualizacoesTests.Run(Check);
// Rede: estado da Steam, bufferbloat e o diagnóstico de um botão (RedeExtraTests.cs)
RedeExtraTests.Run(Check);
// Plano de dados, teste de rede, partilha e diagnóstico: o que a app diz bate com o que mediu (PlanoDadosRedeTests.cs)
PlanoDadosRedeTests.Run(Check);
// Test under load numa linha rápida: dá nota, diz o que quer dizer e o que mede enquanto corre (TesteSobCargaTests.cs)
TesteSobCargaTests.Run(Check);
// Idle e Achievements: regras, schema, protocolo, histórico e os helpers a sério sem a Steam (IdleConquistasTests.cs)
await IdleConquistasTests.Run(Check, Env);
// A app, os testes e os workflows no .NET 10 LTS, com o exe publicado como era (Dotnet10Tests.cs)
Dotnet10Tests.Run(Check);
// Um comando, um nome: Change IP, Change IP & rejoin, Next account, e os textos repetidos (NomesFixosTests.cs)
NomesFixosTests.Run(Check);
// Quick actions: a pílula de cima com o menu dos três, a linha dos passos e o passo de fora riscado (QuickActionsTests.cs)
QuickActionsTests.Run(Check);
// O registo das páginas: a barra lateral lê dele, nada fixo no XAML (PageRegistryTests.cs)
PageRegistryTests.Run(Check);
// A barra lateral A: lista com grupos e fixadas a partir de 1336 px, fichas por baixo, Automatic/Expanded/Compact (BarraLateralTests.cs)
BarraLateralTests.Run(Check);
// A procura Ctrl+K na barra de cima: páginas, Quick actions e definições (ProcuraTests.cs)
ProcuraTests.Run(Check);
// Page settings abre só as definições da página; a roda da Regions abre a faixa na página (DefinicoesDaPaginaTests.cs)
DefinicoesDaPaginaTests.Run(Check);
// As páginas dos módulos (Crosshairs) e as peças comuns: zona, erro, vazio, pergunta no ecrã (PaginasModulosTests.cs)
PaginasModulosTests.Run(Check);
// Correções da barra lateral depois da crítica contra a 1.1.1: fixadas, grupos guardados, teclado e UI Automation (BarraCorrecoesTests.cs)
BarraCorrecoesTests.Run(Check);
// Reorganizar sem tirar: Steam through the phone junto dos modos, a vista das Accounts sozinha (ReorganizarTests.cs)
ReorganizarTests.Run(Check);
// Settings em três níveis: a app numa secção de cada vez, a página no seu painel, os módulos à parte (SettingsNiveisTests.cs)
SettingsNiveisTests.Run(Check);
// Connection: o modo de ligação à parte da proteção, e o servidor que o Game only bloqueou (ConnectionModoTests.cs)
ConnectionModoTests.Run(Check);
// O resto da revisão crítica para a 1.2 (CriticoRestoTests.cs)
await CriticoRestoTests.Run(Check);
// Kicks e bans vistos também em contas novas: localconfig.vdf mudado numa linha, a Steam a fechar, o CS2 pela linha de comandos (ConsolaBansTests.cs)
ConsolaBansTests.Run(Check);
// Uma pergunta que a app abre sozinha espera pela que está aberta em vez de a fechar e responder "não" por ela (PerguntaSobrePerguntaTests.cs)
PerguntaSobrePerguntaTests.Run(Check);
// Uma pergunta que vem depois de uma espera (Perfis, Update, sair de No phone, hotspot) não fecha a que abriu entretanto
PerguntaDepoisDaEsperaTests.Run(Check);
PerguntaUpdateTests.Run(Check);
PerguntaProtecaoTests.Run(Check);
PerguntaHotspotTests.Run(Check);
// O motivo das automations de servidor paradas volta ao Log em cada sessão do CS2, e o aviso sem consola diz que param (MotivoDaVigiaTests.cs)
MotivoDaVigiaTests.Run(Check);
// O chat, uma mensagem de plugin ou um nome não fazem um ban nem põem o servidor na firewall (ChatNaoEBanTests.cs)
ChatNaoEBanTests.Run(Check);
// A Firewall do Guard por comportamento: broker que grava, Firewall em memória, placas de mentira (GuardFirewallTests.cs)
await GuardFirewallTests.Run(Check);
// Nada sai por casa com a proteção ligada: um oráculo que lê as regras e sequências ao acaso de semente fixa (LeakInvariantTests.cs)
await LeakInvariantTests.Run(Check);
// O Update com a proteção ligada: a cópia nova não manda nada por casa enquanto mede o IP (SaidaNoUpdateTests.cs)
await SaidaNoUpdateTests.Run(Check);
// Whole PC com o IP do telemóvel por verificar: o ecrã diz onde está o resto do PC e o que está mesmo bloqueado (TextoPcInteiroTests.cs)
await TextoPcInteiroTests.Run(Check);
// Desligar a proteção e mudar o modo sem um clique: TurnProtectionOff e SetMode (ProtecaoModoTests.cs)
ProtecaoModoTests.Run(Check);
// A configuração do projeto: só desliga a lista fechada e mostra avisos, assinada com chave própria (ConfigRemotaTests.cs)
await ConfigRemotaTests.Run(Check);
// Data updates: dados assinados que a app já lê, nunca software; cada recusa com o seu teste (DataUpdatesTests.cs)
await DataUpdatesTests.Run(Check);
// O Game State Integration do CS2: o cfg, o servidor só em 127.0.0.1 com token, a partida, o Discord, o Idle, o Remove e um ataque (GameStateTests.cs)
await GameStateTests.Run(Check);
// Is Pickroute safe? no primeiro arranque, uma vez e só em instalações novas; a frase da faixa manda para o Change IP (PrimeiroArranqueTests.cs)
PrimeiroArranqueTests.Run(Check);
// A roda das Regions: o botão do limite arrasta o Ping under e o nome do continente muda o continente, não a cidade ao lado (CliquesRodaTests.cs)
CliquesRodaTests.Run(Check);
// As animações pelo Motion (curtas, com curva, nenhuma com "reduzir animações") e os sons da app com alerta e aviso (MovimentoSonsTests.cs)
MovimentoSonsTests.Run(Check);
// Cada clique responde: o botão a trabalhar diz o que faz, "✓ Saved" e "✓ Copied" no sítio, recusas em jogo ouvem-se (RespostaCliquesTests.cs)
RespostaCliquesTests.Run(Check);
// Usabilidade, 2.ª passagem: a pasta de definições pelo nome, um nome para o teste e para a proteção, caminhos de Settings (Usabilidade2Tests.cs)
Usabilidade2Tests.Run(Check);
// A instalação em passos (língua, o que entra, opções, onde), as portas sem repetir a escolha e o What's new (InstaladorTests.cs)
InstaladorTests.Run(Check);
// Depois de atualizar, o ecrã do que é novo com um interruptor por página; Crosshairs e Discord com interruptor; o Pinned editável (EntradaPinnedTests.cs)
EntradaPinnedTests.Run(Check);
// Instalar ou atualizar com o CS2 aberto pergunta primeiro, sem segundo UAC; Idle e Achievements dizem que não pedem password (InstalarComJogoAbertoTests.cs)
InstalarComJogoAbertoTests.Run(Check);
// Uma semana de estatísticas: Refresh all com a lista vazia, cliques que contavam como sem efeito, o IP que copia, o aviso de atualização (PainelCliquesTests.cs)
PainelCliquesTests.Run(Check);
// Espaçamentos e alinhamentos: o título no mesmo sítio, a pesquisa numa janela estreita, a Regions a 200 %, o instalador (PolimentoUiTests.cs)
PolimentoUiTests.Run(Check);
// Fechar a app a meio de um Log in noutra conta: a troca abre a Steam antes de a app sair (FecharDuranteTrocaTests.cs)
await FecharDuranteTrocaTests.Run(Check);
// Next account só volta a um servidor recente; quando o CS2 não abre, o Log diz porquê (RejoinRecenteTests.cs)
RejoinRecenteTests.Run(Check);
// Um rejoin nunca leva para outro servidor: numa partida da Valve só muda o IP, e com o CS2 noutro servidor não volta ao antigo (RejoinOndeEstasTests.cs)
RejoinOndeEstasTests.Run(Check);
// Install com a mesma versão: só fica o exe instalado quando é o mesmo ficheiro ou mais novo; outra build da mesma versão é substituída (InstalarMesmaVersaoTests.cs)
InstalarMesmaVersaoTests.Run(Check);
// Contagens com singular e plural certos no Log e nos textos (PluraisTests.cs)
PluraisTests.Run(Check);
// Instalador: Custom sempre lá, cada passo com a altura do conteúdo, link na cor de destaque, contagem dos módulos e o aviso em blocos (UiInstaladorTests.cs)
UiInstaladorTests.Run(Check);
// Os ícones: a nossa fonte à frente da Segoe, igual ao desenho, com todos os caracteres que a app usa e a mesma tinta na barra (IconesTests.cs)
IconesTests.Run(Check);
// Idle, Achievements, Feature ideas, Regions, o plano de dados e o crash: horas à direita, 700 px ao redimensionar, Status, Done no fim, textos curtos, 100 % a vermelho, Last match (UiPaginasTests.cs)
UiPaginasTests.Run(Check);
// Accounts: etiquetas compridas cortadas a 240 px com a dica inteira; os 9 Cooldown do menu da conta num submenu (UiAccountsTests.cs)
UiAccountsTests.Run(Check);
// Cópias datadas pela ordem em que foram feitas, não pelo nome (formato regional, relógio); o telemóvel depois de um crash a meio do Change IP; a escrita segura no disco (CopiasECortesTests.cs)
CopiasECortesTests.Run(Check);
// A janela abre onde ficou e volta ao centro sem o ecrã; os caminhos "Settings > X" dizem a secção; o tour diz o que o Next account faz (JanelaLugarTests.cs)
JanelaLugarTests.Run(Check);
// A pílula do comando lê-se inteira na barra de cima da janela mínima a 1440 px, uma só barra de progresso na Connection, e o toast que desce não fica duplicado (PilulaToastTests.cs)
PilulaToastTests.Run(Check);
// A troca de IP não diz "All good" nos Checks, a Configs entra pronta, o diálogo e o sino saem em 120 e 100 ms, e o nome do comando na pílula fica inteiro (TransicoesTests.cs)
TransicoesTests.Run(Check);
// O ×2 só aparece com o lugar inteiro, a Configs diz "Loading configs…" numa leitura lenta, nada mexe sem as animações do Windows e o stress de toasts e páginas (RetoquesTests.cs)
RetoquesTests.Run(Check);
// Change IP com o cabo a cair, o Quit a meio do reset do tethering, automações e o botão do tethering durante a troca (TrocaIpConflitosTests.cs)
await TrocaIpConflitosTests.Run(Check);
// Change IP cortado pelo cabo com os dados desligados: o toast vermelho sai quando o telemóvel volta, e o Log diz como acabou e o IP com que voltou (TrocaIpCaboForaTests.cs)
await TrocaIpCaboForaTests.Run(Check);
// Player flags e Servers: barra em duas linhas, linha curta, jogador com teclado, Label, números da app, tempo como no Idle, link "Player flags (N)", lista da altura do painel, cor da etiqueta e Flag as Cheater (UiFlagsServersTests.cs)
UiFlagsServersTests.Run(Check);
// Teclado e leitor de ecrã: nomes por linha, a dica da caixa como nome, títulos de grupo, contraste da borda com foco e do "Won't do", Ctrl+F na pesquisa da página e o Tab uma vez nas listas grandes (UiTecladoTests.cs)
UiTecladoTests.Run(Check);
// Bugs lógicos do uso real e da varredura por áreas, um teste por correção (BugsLogicosTests.cs)
BugsLogicosTests.Run(Check);
// O Windows que recusa o exe novo: update sem caminho, mudança de pasta sem repetir, DLL mapeada que segura a pasta, pasta antiga perguntada uma vez (BloqueioWindowsTests.cs)
BloqueioWindowsTests.Run(Check);
// Toast de ban e de kick: nome do servidor quando se sabe, botão Change IP & rejoin quando leva de volta, ban a vermelho (UiKickBanTests.cs)
UiKickBanTests.Run(Check);
// O caminho de um jogador novo: a visita pela ordem do que se usa sem telemóvel, sem paragens de páginas desligadas, e o "Pick one to go on" do instalador (TourPrimeiroCaminhoTests.cs)
TourPrimeiroCaminhoTests.Run(Check);
// Achados que ficaram da varredura por áreas, confirmados no código e corrigidos (CorrecoesPassagemTests.cs)
CorrecoesPassagemTests.Run(Check);
// O verde "Protected" só depois de verificar a Firewall (serviços, perfis, política de grupo), as regras e as rotas, por um só caminho (ProtecaoVerdeTests.cs)
ProtecaoVerdeTests.Run(Check);
// O Phone setup com três maneiras: o ADB recomendado e só depois do telemóvel, a saída sem controlo automático, os bloqueios sem ADB, a oferta no máximo 3 vezes e o aviso de um só Wi-Fi (PhoneSetupCaminhosTests.cs)
PhoneSetupCaminhosTests.Run(Check);
// A segunda parte: a visita abre as páginas, Pick my regions que se vê, o fim do Phone setup, o cabo sem depuração, promessas e erros (TourPontosAplicadosTests.cs)
TourPontosAplicadosTests.Run(Check);
// O que se promete ao público é o que o código faz: a app, o README e os docs, o site (PromessasTests.cs)
PromessasTests.Run(Check);
// Segurança da 1.2.1: linhas forjadas no console.log, a porta e a pasta do adb, a tarefa de arranque, cópias partilhadas e nomes no Log (Seguranca121Tests.cs)
await Seguranca121Tests.Run(Check);
// O editor das automações: o senão da cadeia à vista, largura fixa, plurais, nomes dos modelos, Esc e Enter, foco, rodapé no ecrã, favoritos e mapas com * (UiEditorAutomacoesTests.cs)
UiEditorAutomacoesTests.Run(Check);
// Erros com saída: o que fazer e Report a problem, Help no Ctrl+K, listas que a procura esvazia, o Remove e as launch options, o Steam pergunta (ErrosComSaidaTests.cs)
ErrosComSaidaTests.Run(Check);
// Correções pequenas do jogo e da ligação: a app aberta a meio de uma partida, o servidor do crash, o jogo de outro utilizador, o timeout da troca de IP, o PC a dormir, o mapa que não é entrada (CenCorrecoesTests.cs)
CenCorrecoesTests.Run(Check);
// Instalação e definições da 1.2.3: reinstalar depois de Remove com Keep noutro disco, o que uma instalação partida deixou, um settings.json por ler e a lista da Valve (Correcoes123InstalacaoTests.cs)
Correcoes123InstalacaoTests.Run(Check);
// Contas Steam: um nome "{" ou "}", o Dota 2 e o Deadlock ao fechar o Steam, o idle do CS2 ao abrir o CS2, o loginusers.vdf nunca vazio (Correcoes123ContasTests.cs)
Correcoes123ContasTests.Run(Check);
// Correções da ligação do telemóvel: a placa é a do telemóvel que o adb lê, o adb só confirma com o Wi-Fi lido e de confiança, erro do adb não é "sem telemóvel", Wi-Fi do telemóvel no hotspot (Correcoes123TelemovelTests.cs)
await Correcoes123TelemovelTests.Run(Check);
// 1.2.3, rede: fim de sessão com Keep, restauro e crash com Save mobile data, arranque com uma sync que lança, Firewall desligada num perfil, netsh noutra língua (Correcoes123RedeTests.cs)
await Correcoes123RedeTests.Run(Check);
// Correções da 1.2.3 nas configs e automações: a cópia original, Undo last sync, a fila, o Preset depois de Undo system changes, o rejoin de outra sessão, o staff que entra sem disparar (Correcoes123AutomacoesTests.cs)
await Correcoes123AutomacoesTests.Run(Check);
// Voltar de uma versão mais nova: o serviço órfão, as regras "blocked on mobile data", a marca DusmSvc e os links pickroute:// (Correcoes123VoltarTests.cs)
await Correcoes123VoltarTests.Run(Check);
// Backups e relatório da 1.2.3: Undo last restore devolve o que tinhas, o backup automático não fica preso, nomes de contas que saíram fora do .zip (Correcoes123BackupsTests.cs)
Correcoes123BackupsTests.Run(Check);
// Instalar: um SRT_Dados numa pasta que outros podem mudar não vira o alvo da instalação (Correcoes123PastaGuardadaTests.cs)
Correcoes123PastaGuardadaTests.Run(Check);
// A primeira abertura contada sem ID (GET /v1/first), com Send e com Don't send, uma vez, de novo na abertura seguinte se falhou, nunca numa atualização (Correcoes123PrimeiraAberturaTests.cs)
await Correcoes123PrimeiraAberturaTests.Run(Check);
// O sinal de app aberta não sai do PC do programador, como a primeira abertura (SinalAbertaPcDevTests.cs)
await SinalAbertaPcDevTests.Run(Check);
// Wait for a slot pedido num jogo da Valve continua nesse jogo e acaba noutro servidor ou noutro jogo depois de sair (Correcoes123VagaValveTests.cs)
Correcoes123VagaValveTests.Run(Check);
// Uma leitura do adb que falhou não muda os endereços do telemóvel nem a partilha USB; só uma resposta lida os muda (Correcoes123LeituraAdbTests.cs)
await Correcoes123LeituraAdbTests.Run(Check);
// 1.2.3, rede: o Windows a desligar com o CS2 aberto fecha o kill switch e o cadeado do CS2 a todas as origens; o fecho com Keep não muda (Correcoes123FimDeSessaoTests.cs)
await Correcoes123FimDeSessaoTests.Run(Check);
// Desfazer na 1.2.3: Undo last sync com duas cópias na fila para a mesma conta, o preset depois de Undo system changes em No phone (Correcoes123DesfazerTests.cs)
Correcoes123DesfazerTests.Run(Check);
// Contas e backups da 1.2.3: Next account sem passo de conta não fecha o Dota 2 nem o Deadlock sem perguntar, Undo last restore com o CS2 aberto não baixa a proteção, nomes de contas que saíram fora das linhas das configs no .zip (Correcoes123ContasBackupTests.cs)
Correcoes123ContasBackupTests.Run(Check);
// Os textos de privacidade dizem o verdadeiro: a app pergunta antes das estatísticas de uso; o sinal anónimo sem ID e o interruptor que o desliga (Correcoes123TextosPrivacidadeTests.cs)
Correcoes123TextosPrivacidadeTests.Run(Check);
await Correcoes123TextosPrivacidadeTests.RunSignal(Check);
// 1.2.3, proteção: o Dota 2 e o Deadlock pelo telemóvel ganham um cadeado como o do CS2, que fecha, sai e é restaurado com ele (Correcoes123OutrosJogosTests.cs)
await Correcoes123OutrosJogosTests.Run(Check);
// Cenários reais: o hotspot depois do cabo, a conta escondida, o ficheiro de config vazio, o Install por cima de uma cópia antiga (CenariosReaisTests.cs)
await CenariosReaisTests.Run(Check);
// Steam pelo telemóvel: o Change IP corta as ligações da Steam só com os blocos da Valve de volta, e a Steam por casa com eles no telemóvel volta a ele (SteamPeloTelemovelTests.cs)
SteamPeloTelemovelTests.Run(Check);
// O reset automático da partilha USB marca-a como a ser ligada: um Change IP a meio espera, como com o botão (PartilhaUsbResetTests.cs)
PartilhaUsbResetTests.Run(Check);
// Dois telemóveis (o do ADB só a carregar, outro a partilhar): o Change IP e o Turn off phone Wi-Fi recusam em vez de mexer no que carrega (DoisTelemoveisTests.cs)
DoisTelemoveisTests.Run(Check);
// A suite em partes: nenhuma classe de fora, a série junta, e uma parte que morre ou prende é FALHA (PartesTests.cs)
PartesTests.Run(Check);
// A gama do IP novo compara-se com a de antes e com as que têm um ban, não com os últimos 30 IPs (GamaDoIpTests.cs)
await GamaDoIpTests.Run(Check);
// Os nomes numa cópia de configs cortada, tapados no relatório, e o que o Install não copia (NomesNoRelatorioTests.cs)
NomesNoRelatorioTests.Run(Check);
// A cfg do CS2 que passa a junção depois de a app a segurar (CfgJuncaoTests.cs)
CfgJuncaoTests.Run(Check);
// Os atalhos, a limpeza da Steam e a cópia antiga não vão parar a outro sítio por uma ligação (EscritasTests.cs)
EscritasTests.Run(Check);
// O telemóvel sai enquanto a proteção se desliga: sem erro, e nada fica por arrumar (TelemovelSaiuTests.cs)
await TelemovelSaiuTests.Run(Check);
// Connection quality esquece a medida de antes quando a ligação do telemóvel cai ou fica por verificar (QualidadeQuedaTests.cs)
QualidadeQuedaTests.Run(Check);

if (Saltos.Resumo(saltos.Quantos) is { } saltadas) Console.WriteLine("\n" + saltadas);
Console.WriteLine(fails == 0 ? "\nTUDO OK" : $"\n{fails} FALHA(S)");
return fails;
