using System.IO;
using SRT;
using SRT.Core;

// Os ramos do Change IP que só corriam nos telemóveis de quem usa: o mesmo IP outra vez, a mesma gama, uma ligação com jitter,
// o modo avião recusado e o hotspot. E o "ligar" que tem de sair mesmo com as funções do telemóvel desligadas a meio.
// Tudo com um telemóvel de mentira: nada sai deste PC.
static class TrocaIpRamosTests
{
    sealed class Falso
    {
        public readonly List<string> Ops = new();
        public Queue<string> Ips = new();                       // o IP que cada espera devolve (vazio: o último outra vez)
        public Func<int, LinkQuality> Mede = _ => new LinkQuality(10, 0, 40, 5, "4G");
        public Func<Adb.Method, string> Erro = _ => null;       // o erro do ciclo, por método
        string _ultimo;

        public IpChangeRun.Ops Ligado() => new()
        {
            Cycle = (m, _) => { Ops.Add("cycle " + m); return Task.FromResult((Erro(m), m)); },
            WaitIp = (_, _) => { Ops.Add("wait"); if (Ips.Count > 0) _ultimo = Ips.Dequeue(); return Task.FromResult(_ultimo); },
            Tether = (_, _) => { Ops.Add("tether"); return Task.FromResult(true); },
            Measure = (_, attempt, _, _) => { Ops.Add("measure"); return Task.FromResult(Mede(attempt)); },
        };

        public int Ciclos => Ops.Count(o => o.StartsWith("cycle ", StringComparison.Ordinal));
    }

    static Task<IpChangeRun.Result> Corre(Falso f, bool hotspot = false, IReadOnlyList<string> earlier = null, bool new16 = false, bool goodLink = false, int max = 3,
        Adb.Method method = Adb.Method.MobileData) =>
        IpChangeRun.Run(new(method, max, 0, hotspot, "203.0.113.10", earlier ?? [], new16, goodLink), f.Ligado(), CancellationToken.None);

    public static async Task Run(Action<string, bool, string> check)
    {
        // A operadora devolve sempre o mesmo IP: gasta as tentativas e acaba sem erro, com esse IP
        var f = new Falso { Ips = new(new[] { "203.0.113.10" }) };
        var r = await Corre(f);
        check("Change IP: o mesmo IP em todas as tentativas gasta-as e não é erro", r.Tries == 3 && r.Error == null && !r.Cancelled && r.Got == "203.0.113.10" && f.Ciclos == 3,
            $"{r.Tries} {r.Error} {r.Got} / {string.Join(" ", f.Ops)}");

        // O mesmo IP e depois um novo: pára no novo
        f = new Falso { Ips = new(new[] { "203.0.113.10", "198.51.100.7" }) };
        r = await Corre(f);
        check("Change IP: pára na primeira tentativa que traz um IP novo", r.Tries == 2 && r.Got == "198.51.100.7" && f.Ciclos == 2, $"{r.Tries} {r.Got}");

        // Gama nova pedida: um IP na gama de um anterior tenta outra vez, e na última tentativa fica com o que veio
        f = new Falso { Ips = new(new[] { "203.0.113.77", "192.0.2.5" }) };
        r = await Corre(f, new16: true);
        check("Change IP: com gama nova pedida, um IP na mesma gama tenta outra vez", r.Tries == 2 && r.Got == "192.0.2.5", $"{r.Tries} {r.Got}");
        f = new Falso { Ips = new(new[] { "198.51.100.1", "198.51.100.2", "198.51.100.3" }) };
        r = await Corre(f, earlier: new[] { "198.51.100.200" }, new16: true);
        check("Change IP: a gama compara-se com os IPs anteriores, e a última tentativa fica com o IP que veio", r.Tries == 3 && r.Got == "198.51.100.3" && r.Error == null, $"{r.Tries} {r.Got}");
        f = new Falso { Ips = new(new[] { "203.0.113.77" }) };
        r = await Corre(f);
        check("Change IP: sem gama nova pedida, um IP na mesma gama serve", r.Tries == 1 && r.Got == "203.0.113.77", $"{r.Tries} {r.Got}");

        // Ligação com jitter: mais tentativas (até ao teto), a seguinte em modo avião, e sem gastar as tentativas do IP
        f = new Falso { Ips = new(new[] { "198.51.100.1", "198.51.100.2", "198.51.100.3", "198.51.100.4", "198.51.100.5", "198.51.100.6", "198.51.100.7" }), Mede = _ => new LinkQuality(10, 0, 40, 30, "4G") };
        r = await Corre(f, goodLink: true);
        check("Change IP: uma ligação com jitter tenta outra vez, no máximo as vezes do teto", r.GoodRetries == Quality.GoodRetries && r.Tries == Quality.GoodRetries + 1 && r.Error == null,
            $"{r.GoodRetries} {r.Tries} / {string.Join(" ", f.Ops)}");
        check("Change IP: depois de uma ligação com jitter, a tentativa seguinte vai em modo avião",
            f.Ops.Where(o => o.StartsWith("cycle ", StringComparison.Ordinal)).SequenceEqual(new[] { "cycle MobileData", "cycle Airplane", "cycle Airplane", "cycle Airplane" }), string.Join(" ", f.Ops));
        f = new Falso { Ips = new(new[] { "198.51.100.1", "198.51.100.2" }), Mede = a => new LinkQuality(10, 0, 40, a == 1 ? 30 : 5, "4G") };
        r = await Corre(f, goodLink: true);
        check("Change IP: uma ligação boa à segunda fica", r.GoodRetries == 1 && r.Tries == 2 && r.Got == "198.51.100.2" && r.Measured == new LinkQuality(10, 0, 40, 5, "4G").Level, $"{r.GoodRetries} {r.Tries} {r.Measured}");

        // O telemóvel recusa o modo avião na nova tentativa: volta ao método escolhido
        f = new Falso { Ips = new(new[] { "198.51.100.1", "198.51.100.2" }), Mede = a => new LinkQuality(10, 0, 40, a == 1 ? 30 : 5, "4G"),
            Erro = m => m == Adb.Method.Airplane ? Adb.Refused + "denied" : null };
        r = await Corre(f, goodLink: true);
        check("Change IP: modo avião recusado, a tentativa repete-se com os dados móveis", r.Error == null && r.Got == "198.51.100.2"
            && f.Ops.Where(o => o.StartsWith("cycle ", StringComparison.Ordinal)).SequenceEqual(new[] { "cycle MobileData", "cycle Airplane", "cycle MobileData" }), string.Join(" ", f.Ops));

        // Um erro do telemóvel acaba logo, com o erro
        f = new Falso { Erro = _ => Adb.Gone };
        r = await Corre(f);
        check("Change IP: um erro do telemóvel acaba à primeira, com o erro", r.Error == Adb.Gone && r.Tries == 1 && !r.Cancelled && f.Ciclos == 1, $"{r.Error} {r.Tries}");

        // Hotspot: nunca modo avião (derrubava o hotspot e o PC com ele) e nunca pede o tethering por USB
        f = new Falso { Ips = new(new string[] { null, "198.51.100.1", "198.51.100.2", "198.51.100.3", "198.51.100.4", "198.51.100.5" }), Mede = _ => new LinkQuality(10, 0, 40, 30, "4G") };
        r = await Corre(f, hotspot: true, goodLink: true);
        check("Change IP no hotspot: nunca vai em modo avião nem pede o tethering", f.Ops.All(o => o != "cycle Airplane" && o != "tether") && r.Error == null, string.Join(" ", f.Ops));

        // Tentativas a menos de 1 contam como 1
        f = new Falso { Ips = new(new[] { "198.51.100.1" }) };
        r = await Corre(f, max: 0);
        check("Change IP: zero ou menos tentativas nas definições corre uma", r.Tries == 1 && f.Ciclos == 1 && r.Got == "198.51.100.1", $"{r.Tries}");

        // ---- O "ligar" sai sempre: funções do telemóvel desligadas enquanto os dados estão desligados
        var enviados = new List<string>();
        var antes = Adb.TestRun;
        try
        {
            Adb.TestRun = args =>
            {
                lock (enviados) enviados.Add(args);
                if (args.Contains("svc data disable")) PhoneWork.Set(false);   // o módulo Phone desligado a meio, em Settings > Modules
                return Task.FromResult(new ProcResult(0, ""));
            };
            var (erro, usado) = await Adb.Cycle("adb.exe", "TESTE123", Adb.Method.MobileData, 0);
            check("Change IP: com as funções do telemóvel desligadas a meio, os dados voltam a ser ligados", erro == null && usado == Adb.Method.MobileData
                && enviados.Count == 2 && enviados[1].EndsWith("shell svc data enable", StringComparison.Ordinal), erro + " / " + string.Join(" | ", enviados));
            enviados.Clear();
            var (erro2, _) = await Adb.Cycle("adb.exe", "TESTE123", Adb.Method.MobileData, 0);
            check("Change IP: com as funções do telemóvel desligadas, uma troca nova não manda nada ao telemóvel", erro2 != null && enviados.Count == 0, erro2 + " / " + string.Join(" | ", enviados));
        }
        finally { Adb.TestRun = antes; PhoneWork.Set(true); }
        check("Change IP: no fim as funções do telemóvel ficam ligadas, como as outras provas esperam", PhoneWork.On, "");

        // ---- Tethering de volta: a linha de estado muda quando o Log diz "on", antes da sincronização que vem a seguir
        var tel = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Phone.cs")).Replace("\r\n", "\n");
        var pede = tel.IndexOf("async Task<(Adapter Adapter, string Why)> TurnOnTethering(", StringComparison.Ordinal);
        var espera = tel.IndexOf("waiting for Windows to see the phone ({0} s)…", pede, StringComparison.Ordinal);
        var diz = tel.IndexOf("report?.Invoke(Loc.F(\"USB tethering is on: Windows sees the phone as {0}.\", phone.Name));", pede, StringComparison.Ordinal);
        var log = tel.IndexOf("Log.Ok($\"USB tethering is on: Windows sees the phone as {phone.Name}", pede, StringComparison.Ordinal);
        var sync = log < 0 ? -1 : tel.IndexOf("await SyncNow(force: true);", log, StringComparison.Ordinal);
        check("Tethering: quando o Windows vê o telemóvel, a linha de estado di-lo com o Log, antes da sincronização",
            pede > 0 && espera > pede && diz > espera && log > diz && sync > log && sync - diz < 400, $"{pede} {espera} {diz} {log} {sync}");

        // ---- O tethering só se desliga e liga quando o teste do IP foi mesmo pelo telemóvel e nada voltou
        check("Tethering: com o teste do IP a sair pelo telemóvel e sem resposta, desliga-se e liga-se", MainWindow.TetherResetHelps(true, 9901, 9901), "");
        check("Tethering: se o Windows manda o teste do IP por outra ligação, o telemóvel fica como está",
            !MainWindow.TetherResetHelps(true, 9902, 9901) && !MainWindow.TetherResetHelps(true, 0, 9901), "");
        check("Tethering: sem pedido de nova tentativa, ou sem o Windows ver o telemóvel, não há reset (pede-se o tethering)",
            !MainWindow.TetherResetHelps(false, 9901, 9901) && !MainWindow.TetherResetHelps(true, 9901, null), "");
        // A decisão usa a rota medida na tentativa: se a rota voltou ao telemóvel depois, o teste nunca foi por ele e o USB fica como está
        var naTentativa = MainWindow.TetherSignal((9902, 9901), 9901, 9901);
        check("Tethering: a rota que voltou ao telemóvel depois da tentativa não desliga e liga o USB",
            naTentativa == (9902, 9901) && !MainWindow.TetherResetHelps(true, naTentativa.Check, naTentativa.Phone), naTentativa.ToString());
        var pelaTentativa = MainWindow.TetherSignal((9901, 9901), 9902, 9901);
        check("Tethering: o teste que foi pelo telemóvel e não voltou reinicia o USB mesmo que a rota tenha saído depois",
            MainWindow.TetherResetHelps(true, pelaTentativa.Check, pelaTentativa.Phone), pelaTentativa.ToString());
        check("Tethering: sem teste nesta troca (o reset antes da 1.ª tentativa), lê-se a rota de agora",
            MainWindow.TetherSignal(null, 9901, 9901) == (9901, 9901) && MainWindow.TetherSignal(null, 9902, null) == (9902, null), "");
        var paraTroca = tel.IndexOf("async Task<bool> TetherForChangeIp(bool again, int attempt, int of, CancellationToken c)", StringComparison.Ordinal);
        var espera2 = tel.IndexOf("async Task<string> WaitForEgressIp(TimeSpan max, CancellationToken ct)", StringComparison.Ordinal);
        var guarda = espera2 < 0 ? -1 : tel.IndexOf("_ipCheckSeen = (Net.BestInterface(Net.EchoIp), egress.Index);", espera2, StringComparison.Ordinal);
        var pergunta = guarda < 0 ? -1 : tel.IndexOf("await Net.EgressPublicIp(egress, cts.Token);", guarda, StringComparison.Ordinal);
        check("Tethering: o Change IP guarda a rota de cada teste do IP antes de perguntar e decide o reset por ela, e di-lo no Log quando o deixa", paraTroca > 0
            && espera2 > 0 && guarda > espera2 && pergunta > guarda && tel.Contains("_ipCheckSeen = null;   // no IP check of this change yet")
            && tel.IndexOf("var (check, phoneIndex) = TetherSignal(_ipCheckSeen, Net.BestInterface(Net.EchoIp), phone?.Index);", paraTroca, StringComparison.Ordinal) > paraTroca
            && tel.IndexOf("var reset = TetherResetHelps(again, check, phoneIndex);", paraTroca, StringComparison.Ordinal) > paraTroca
            && tel.IndexOf("so USB tethering is left as it is.", paraTroca, StringComparison.Ordinal) > paraTroca && tel.Contains("TetherAt = TetherForChangeIp,"), $"{espera2} {guarda} {pergunta}");

        // ---- Uma placa que não se lê fica dita no Log, com o tipo do erro
        var linha = Net.ScanSkipped("Ethernet 7", new InvalidOperationException("boom"));
        check("Placas: a que não se lê fica no Log pelo nome, com o tipo e a mensagem do erro", linha.Contains("\"Ethernet 7\"") && linha.Contains("InvalidOperationException") && linha.Contains("boom"), linha);
        var adapters = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "Network", "Adapters.cs"));
        check("Placas: o Scan regista a placa que deixa de fora", adapters.Contains("catch (Exception ex) { Log.WarnOnce(\"scan|\" + ScanKey(ni), ScanSkipped(ScanKey(ni), ex)); }"), "");

        // ---- A suite conta o que salta
        var texto = new StringWriter();
        var conta = new Saltos(texto);
        conta.WriteLine("OK   uma");
        conta.WriteLine("SALTO outra (depende do PC)");
        conta.Write("SALTO a meio da linha não conta até acabar");
        conta.WriteLine("");
        conta.WriteLine("OK   SALTO no meio do texto não conta");
        check("Suite: as linhas SALTO contam-se, e só as que começam assim", conta.Quantos == 2 && texto.ToString().Contains("SALTO outra"), conta.Quantos.ToString());
        check("Suite: o resumo diz quantas foram saltadas, e nada quando nenhuma", Saltos.Resumo(0) == null && Saltos.Resumo(1)!.StartsWith("1 SALTO") && Saltos.Resumo(6)!.StartsWith("6 SALTO"), "");
        var programa = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "tests", "Program.cs")).Replace("\r\n", "\n");
        check("Suite: o resumo sai antes do veredicto, que fica na última linha",
            programa.IndexOf("Saltos.Resumo(saltos.Quantos)", StringComparison.Ordinal) is > 0 and var a && a < programa.IndexOf("Console.WriteLine(fails == 0 ? \"\\nTUDO OK\"", StringComparison.Ordinal), "");

        // ---- Só os SALTO da lista curta: qualquer outro é uma FALHA no fim, neste PC e no runner
        List<string> Falhas(bool noRunner, params string[] linhas)
        {
            var s = new Saltos(new StringWriter(), noRunner);
            foreach (var l in linhas) s.WriteLine(l);
            var falhas = new List<string>();
            s.Fecha((n, ok, d) => { if (!ok) falhas.Add(d); });
            return falhas;
        }
        var daLista = Saltos.Permitidos.Select(n => $"SALTO {n} (precisa de admin ou do modo de programador)").Append("SALTO Arranque (caminho, admin): o exe ou a pasta de cima").ToArray();
        check("Suite: os 7 SALTO da lista curta não falham", Saltos.Permitidos.Length == 7 && Falhas(false, daLista).Count == 0, string.Join(" | ", Falhas(false, daLista)));
        var fora = Falhas(false, "OK   uma", "SALTO Cartão: hard link (não foi possível criar)", "SALTO SafeFile: apagar um linkzinho", "SALTO Steam encontrado (depende do PC) ", "SALTO Processos: os helpers (só sem admin; este processo é admin)", "SALTO Outra conta no UAC: sem utilizador na sessão");
        check("Suite: um SALTO fora da lista é uma FALHA neste PC, também os de Env, de admin e só do runner, e um nome que só começa como um da lista",
            fora.SequenceEqual(["Cartão: hard link (não foi possível criar)", "SafeFile: apagar um linkzinho", "Steam encontrado (depende do PC)", "Processos: os helpers (só sem admin; este processo é admin)", "Outra conta no UAC: sem utilizador na sessão"]), string.Join(" | ", fora));
        var runner = Falhas(true, "SALTO Steam encontrado (depende do PC) ", "SALTO Processos: os helpers (só sem admin; este processo é admin)", "SALTO Outra conta no UAC: sem utilizador na sessão",
            "SALTO .NET 10: NativeDirSafe com uma pasta extraída real (nenhuma base em ProgramData neste PC)", "SALTO Saídas: a imagem do diálogo largada (as animações do Windows estão desligadas)", "SALTO Limpeza: link simbólico (precisa de admin)", "SALTO Linked: não deu para criar a junção");
        check("Suite: no runner do GitHub ficam também os de Env, os de admin e os três do runner, mas não outro", runner.SequenceEqual(["Linked: não deu para criar a junção"]), string.Join(" | ", runner));
        check("Suite: o fim da corrida passa os SALTO fora da lista ao Check, antes do resumo e do veredicto",
            programa.IndexOf("saltos.Fecha(Check);", StringComparison.Ordinal) is > 0 and var fecha && fecha < programa.IndexOf("Saltos.Resumo(saltos.Quantos)", StringComparison.Ordinal)
            && programa.Contains("new Saltos(Console.Out, noRunner: Environment.GetEnvironmentVariable(\"GITHUB_ACTIONS\") == \"true\")"), "");

        // ---- O que corre no runner do GitHub (a rota, a tabela de rotas, o Notepad) falha lá como aqui: Check, não Env (que no CI faz SALTO)
        foreach (var nome in new[] { "Rota escolhida pelo Windows", "Tabela de rotas lida (netsh)", "Notepad pode abrir" })
            check($"Suite: \"{nome}\" falha no CI em vez de saltar", programa.Contains($"Check(\"{nome}\"") && !programa.Contains($"Env(\"{nome}\""), "");

        // ---- A Firewall já não tem escritores diretos que ninguém chama (tudo passa pelo broker)
        var firewall = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "Network", "Firewall.cs"));
        check("Firewall: sem RemoveAll nem RemoveProtection diretos; os do broker ficam", !firewall.Contains("public static void RemoveAll(") && !firewall.Contains("public static void RemoveProtection(")
            && File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "Network", "NetworkBroker.cs")).Contains("public static void RemoveProtection(this INetworkBroker broker)"), "");
    }
}
