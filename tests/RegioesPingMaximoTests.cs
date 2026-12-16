#nullable enable
using System.IO;
using System.Reflection;
using SRT;

// O ping máximo do CS2 na Regions. Na 1.1.0, só com Madrid permitida, o CS2 não entrava num servidor de Madrid. A regra estava certa,
// mas o CS2 continua a dar ping às regiões bloqueadas pelos relays permitidos ("dlhr: 38ms via mad (front=16ms, back=22ms)") e, com
// mm_dedicated_search_maxping=150, o matchmaking pô-lo em Estocolmo por Madrid ("Ping = 64 = 16+48"). O aviso só dava o limite de
// baixo ("{0} or more"). Agora dá o intervalo: do ping da permitida mais lenta a um abaixo da bloqueada mais perto, como o CS2 a vê;
// diz quando o intervalo não existe; e fica em aviso quando o ping máximo que o CS2 tem agora está fora.
// Tudo por reflexão, para o ficheiro compilar também no código da 1.1.0 e aí falhar.
static class RegioesPingMaximoTests
{
    static Type? T(string n) => typeof(MainWindow).Assembly.GetType("SRT.Core." + n);
    static object? M(string name, params object?[] a)
    {
        try { return T("MaxPing")?.GetMethod(name)?.Invoke(null, a); }
        catch (TargetInvocationException e) { throw e.GetBaseException(); }
    }
    static object? P(object? o, string name) => o?.GetType().GetProperty(name)?.GetValue(o);
    static string Repo(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static object? Regions(params (string City, string[] Codes, bool On, int Ms)[] rows)
    {
        if (T("RegionPing") is not { } t) return null;
        var arr = Array.CreateInstance(t, rows.Length);
        for (var i = 0; i < rows.Length; i++)
            arr.SetValue(Activator.CreateInstance(t, rows[i].City, (IReadOnlyList<string>)rows[i].Codes, rows[i].On, rows[i].Ms), i);
        return arr;
    }

    // Uma tabela real do console.log às 17:16:48 (cortada), e uma mais antiga antes dela: conta a última.
    const string Console = """
        11/29 16:31:02 Measured RTT to 35 POPs.  mm_dedicated_search_maxping=200
        11/29 16:31:02   mad: 9ms via direct route
        11/29 16:31:02 Obtained direct RTT measurements to relays in 1 POPs.  Closest 1 are:
        11/29 17:16:48 SDR ping location: mad=16+1,par=32+3,dlhr=/38+1,lhr=/39+3,fra=/41+3,dfra=/41+3,ams=/42+3
        11/29 17:16:48 Measured RTT to 35 POPs.  mm_dedicated_search_maxping=150
        11/29 17:16:48 (This list may include POPs without any gameservers)
        11/29 17:16:48   mad: 16ms via direct route
        11/29 17:16:48   par: 32ms via direct route
        11/29 17:16:48   dlhr: 38ms via mad (front=16ms, back=22ms)
        11/29 17:16:48   lhr: 39ms via par (front=32ms, back=7ms)
        11/29 17:16:48   fra: 41ms via par (front=32ms, back=9ms)
        11/29 17:16:48   dfra: 41ms via par (front=32ms, back=9ms)
        11/29 17:16:48   sto: 64ms via mad (front=16ms, back=48ms)
        11/29 17:16:48   iad: 109ms via par (front=32ms, back=77ms)
        11/29 17:16:48   -- below this line ping exceeds mm_dedicated_search_maxping --
        11/29 17:16:48   eat: 163ms via par (front=32ms, back=131ms)
        11/29 17:16:48 Obtained direct RTT measurements to relays in 2 POPs.  Closest 2 are:
        11/29 17:16:48   mad: 16ms
        """;

    public static void Run(Action<string, bool, string> check)
    {
        // ---------------- A tabela do CS2 no console.log
        object? table = null;
        try { table = M("ReadTable", Console.Split('\n').Select(l => l.TrimEnd('\r')).ToList()); } catch { }
        var pops = P(table, "Pops") as System.Collections.IDictionary;
        string Pop(string code) => pops?[code] is { } p ? $"{P(p, "Ms")}|{P(p, "Via")}|{P(p, "Back")}" : "";
        check("Ping máximo: lê a última tabela do CS2 no console.log, com o ping máximo que ele tinha e as voltas por outro relay",
            P(table, "MaxPing") is 150 && pops?.Count == 9 && Pop("mad") == "16||0" && Pop("dlhr") == "38|mad|22" && Pop("sto") == "64|mad|48"
            && Pop("eat") == "163|par|131", $"{P(table, "MaxPing")} {pops?.Count} {Pop("mad")} {Pop("dlhr")}");
        check("Ping máximo: sem tabela no console, nada", Try(() => T("MaxPing") != null && M("ReadTable", new List<string> { "11/29 17:16:48 Ping measurement completed" }) == null), "");

        // ---------------- O ficheiro de convars da conta
        check("Ping máximo: o ficheiro de convars sem a linha é o 150 do CS2, com ela o valor dela, sem ficheiro nada",
            Try(() => M("ReadConvars", "\"config\"\n{\n\t\"convars\"\n\t{\n\t\t\"cl_buymenu_ct_nextround_high\"\t\t\"5000\"\n\t}\n}") is 150
                && M("ReadConvars", "\t\t\"mm_dedicated_search_maxping\"\t\t\"35\"\n") is 35 && M("ReadConvars", new object?[] { null }) == null), "");
        var at = new DateTime(2026, 11, 29, 17, 0, 0);
        check("Ping máximo: conta o mais novo, o ficheiro (gravado quando a definição muda) ou a última tabela do log",
            Try(() => M("Current", 35, at.AddMinutes(5), 150, at) is 35 && M("Current", 35, at, 150, at.AddMinutes(5)) is 150
                && M("Current", null, null, 150, at) is 150 && M("Current", 35, at, null, null) is 35), "");

        // ---------------- O intervalo, com os números dessa tabela
        // Madrid e Paris permitidas; Londres, Frankfurt e Estocolmo bloqueadas, com o ping direto da app mais alto que o do CS2
        var owner = Regions(("Madrid", new[] { "mad" }, true, 16), ("Paris", new[] { "par" }, true, 32),
            ("London", new[] { "lhr", "dlhr" }, false, 45), ("Frankfurt", new[] { "fra", "dfra" }, false, 44), ("Stockholm", new[] { "sto", "sto2", "dsto" }, false, 70));
        object? range = null;
        try { range = M("Range", owner, table); } catch { }
        // Mudado a 16 dez.: era "de 32 (Paris)". Paris é só relay (sem servidores do CS2), por isso a permitida mais lenta com servidores
        // é Madrid (16), e o intervalo 16 a 37 tem folga: há valor seguro (27)
        check("Ping máximo: de 16 (Madrid; Paris é só relay) a 37, um abaixo de Londres como o CS2 a vê (16 de Madrid + 22), não os 45 da app",
            P(range, "Low") is 16 && P(range, "High") is 37 && P(range, "NearestOff") as string == "London" && P(range, "Fits") is true && P(range, "Pick") is 27,
            $"{P(range, "Low")} {P(range, "High")} {P(range, "NearestOff")} {P(range, "Pick")}");
        // Desde a auditoria da 1.2.4 (D2): 32 a 37 tem menos de 5 ms de folga de cada lado, por isso a dica já não dá 35 como seguro
        // (era o que os testes abaixo pediam) e diz o mesmo que o botão. O texto com número segue noutro intervalo, largo (26 a 37).
        object? wide = null;
        try { wide = Activator.CreateInstance(T("MaxPingRange")!, "Paris", 26, "London", 38, false, null); } catch { }
        object? noTable = null;
        try { noTable = M("Range", owner, null); } catch { }
        // O ping direto da app não é o ping "via" do CS2 (Madrid: 56 para a app, 98 para o CS2 por Frankfurt): sem tabela não há teto
        check("Ping máximo: sem a tabela do CS2 não usa o ping da própria app para as bloqueadas, fica por saber",
            P(noTable, "NearestOff") == null && P(noTable, "Unsure") is true, $"{P(noTable, "High")} {P(noTable, "NearestOff")}");
        // A tabela é de antes de Madrid ser bloqueada: a volta por Madrid já não existe, conta o ping da app
        // 16 dez.: Amesterdão ligado, porque Paris (só relay) sozinho já não dá intervalo; a volta de Londres por Paris continua a contar
        var madOff = Regions(("Madrid", new[] { "mad" }, false, -1), ("Paris", new[] { "par" }, true, 32), ("Amsterdam", new[] { "ams" }, true, 30), ("London", new[] { "lhr", "dlhr" }, false, 45));
        object? stale = null;
        try { stale = M("Range", madOff, table); } catch { }
        check("Ping máximo: uma volta por um relay que agora está bloqueado não conta (Londres por Paris: 32 + 7)",
            P(stale, "NearestOff") as string == "London" && P(stale, "NearestOffMs") is 39, $"{P(stale, "NearestOff")} {P(stale, "NearestOffMs")}");

        // ---------------- O aviso
        string Head(object? a) => P(a, "Head") as string ?? "";
        bool Alert(object? a) => P(a, "Alert") is true;
        object? Adv(object? r, int? now) { try { return M("Advice", r, now); } catch { return null; } }
        var owner150 = Adv(range, 150);
        var ownerDetail = P(owner150, "Detail") as string ?? "";
        // 16 dez.: era "32 a 37, sem valor seguro". Com Paris só relay o intervalo é 16 a 37 e o valor seguro é 27
        check("Ping máximo: no caso real (16 a 37) os 150 são aviso, com o intervalo, a volta pelo relay e um valor seguro",
            Alert(owner150) && Head(owner150) == "CS2's Max Acceptable Matchmaking Ping is 150, so it can still put you in London. Set it between 16 and 37."
            && ownerDetail.Contains("CS2 can still reach London, which is off, at about 38 ms through a region you left on")
            && ownerDetail.Contains("27 is a safe pick"), Head(owner150) + " | " + ownerDetail);
        var at150 = Adv(wide, 150);
        check("Ping máximo: com os 150 do CS2 é um aviso, diz onde ele ainda o pode pôr e o intervalo",
            Alert(at150) && Head(at150) == "CS2's Max Acceptable Matchmaking Ping is 150, so it can still put you in London. Set it between 26 and 37.", Head(at150));
        var detail = P(at150, "Detail") as string ?? "";
        check("Ping máximo: o texto aberto explica a volta pelo relay permitido e dá um número e o comando do console",
            detail.Contains("CS2 can still reach London, which is off, at about 38 ms through a region you left on") && detail.Contains("between 26 and 37")
            && detail.Contains("32 is a safe pick") && detail.Contains("mm_dedicated_search_maxping 32") && !detail.Contains("or more"), detail);
        var at32 = Adv(wide, 32);
        check("Ping máximo: dentro do intervalo diz que está certo, sem aviso", !Alert(at32) && Head(at32) == "CS2's Max Acceptable Matchmaking Ping is 32: right for these regions.", Head(at32));
        var at20 = Adv(wide, 20);
        check("Ping máximo: abaixo da permitida mais lenta é aviso, e diz qual fica de fora",
            Alert(at20) && Head(at20) == "CS2's Max Acceptable Matchmaking Ping is 20, so it won't use Paris. Set it between 26 and 37.", Head(at20));
        var unknown = Adv(wide, null);
        check("Ping máximo: sem saber o do CS2, dá o intervalo e não é aviso", !Alert(unknown) && Head(unknown) == "In CS2, set Max Acceptable Matchmaking Ping between 26 and 37.", Head(unknown));

        // Lisboa bloqueada mas perto de Madrid (16 + 5): qualquer limite que deixe Paris deixa Lisboa
        // 16 dez.: Frankfurt em vez de Paris (só relay, que já não conta como a permitida mais lenta); os números são os mesmos
        var lisbon = Regions(("Madrid", new[] { "mad" }, true, 16), ("Frankfurt", new[] { "fra" }, true, 32), ("Lisbon", new[] { "lis" }, false, 12));
        object? lisTable = null;
        try { lisTable = M("ReadTable", new List<string> { "Measured RTT to 3 POPs.  mm_dedicated_search_maxping=150", "  lis: 21ms via mad (front=16ms, back=5ms)" }); } catch { }
        object? noFit = null;
        try { noFit = M("Range", lisbon, lisTable); } catch { }
        var noFitAdv = Adv(noFit, 150);
        check("Ping máximo: sem intervalo (uma bloqueada mais perto que uma permitida) di-lo com clareza, e diz o que fazer",
            P(noFit, "Fits") is false && Alert(noFitAdv) && Head(noFitAdv) == "No max ping keeps CS2 out of Lisbon: it's closer than Frankfurt."
            && (P(noFitAdv, "Detail") as string ?? "").Contains("To stay out of Lisbon, turn Frankfurt off too."), Head(noFitAdv));
        // Um número só: Frankfurt a 32 e Londres a 33 (16 dez.: era Paris, que é só relay)
        var tight = Regions(("Frankfurt", new[] { "fra" }, true, 32), ("London", new[] { "lhr" }, false, 33));
        object? tightTable = null, one = null;
        try { tightTable = M("ReadTable", new List<string> { "Measured RTT to 2 POPs.  mm_dedicated_search_maxping=150", "  fra: 32ms via direct route", "  lhr: 33ms via fra (front=32ms, back=1ms)" }); } catch { }
        try { one = M("Range", tight, tightTable); } catch { }
        // Era "diz esse número" (32): um número só não tem folga nenhuma para o ping variar, e desde a auditoria da 1.2.4 (D2) a dica
        // diz o mesmo que o botão, que não há valor seguro, e o que desligar
        check("Ping máximo: quando o intervalo é um número só, diz que não há valor seguro e o que desligar",
            Head(Adv(one, null)) == "No safe max ping keeps CS2 out of London." && (P(Adv(one, null), "Detail") as string ?? "").Contains("turn Frankfurt off too"), Head(Adv(one, null)));

        // Em pt-BR o intervalo entra na frase
        string pt = "";
        var th = new Thread(() =>
        {
            var before = Loc.Lang;
            try { Loc.Init("pt-BR"); pt = Head(Adv(wide, 150)); }
            catch { }
            finally { Loc.Init(before); }
        });
        th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
        check("Ping máximo: em pt-BR o aviso e o intervalo estão traduzidos",
            pt == "O Max Acceptable Matchmaking Ping do CS2 está em 150, então ele ainda pode colocar você em London. Ponha o valor entre 26 e 37.", pt);

        // ---------------- A página usa-o, e só lê os ficheiros do CS2
        var page = Repo("src", "Views", "MainWindow.Regions.cs");
        check("Ping máximo: a página Regions mostra o aviso novo, abre-o e põe-no em Warn quando o do CS2 está fora",
            page.Contains("MaxPingAdviceNow(_regions)") && page.Contains("if (advice.Alert && !_maxPingAlert) RegionsTipFold.IsExpanded = true;")
            && page.Contains("RegionsMaxPingHead.Foreground = advice.Alert ? Ui.Warn : Ui.Muted;")
            && !page.Contains("Loc.F(\"In CS2, set Max Acceptable Matchmaking Ping to {0} or more.\", worst)"), "");
        var core = File.Exists(Path.Combine(SecurityTests.Repo(), "src", "Core", "Network", "MaxPing.cs")) ? Repo("src", "Core", "Network", "MaxPing.cs") : "";
        check("Ping máximo: os ficheiros do CS2 são só lidos (nada escreve o ping máximo)",
            core.Length > 0 && !core.Contains("File.Write") && !core.Contains("FileAccess.Write") && !core.Contains("StreamWriter") && !page.Contains("mm_dedicated_search_maxping\" ") && page.Contains("set.Get(CfgPart.Machine), set.Get(CfgPart.Convars)"), "");
    }

    static bool Try(Func<bool> f) { try { return f(); } catch { return false; } }
}
