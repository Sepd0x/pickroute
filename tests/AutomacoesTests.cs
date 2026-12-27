using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Automações, primeira parte (src/Core/Automation, src/Views/MainWindow.Automation.cs): o motor com um mundo falso (nada de janela,
// telemóvel, Steam nem Firewall), os limites contra ciclos, nada que baixe a proteção sem um sim no ecrã, Testar sem fazer sem efeitos,
// e as automações que a app já tinha a fazer o mesmo de antes (só ganharam uma linha no registo).
static class AutomacoesTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");   // a checkout with autocrlf has CRLF

    /// <summary>A app como o motor a vê, com tudo à mão: cada Run conta, cada pergunta no ecrã também.</summary>
    sealed class Mundo : IAutoWorld
    {
        public bool Cs2 = true, InList = true, Partida, Janela = true, Sim = true, Falha, IdleOk = true;
        public string Ocupado;
        public AutoLevel? NivelPreset;
        public readonly List<string> Feitos = new();
        public int Perguntas, Planos;
        /// <summary>Uma ação que não se pode planear agora (sem outra conta, por exemplo).</summary>
        public string NaoPode;
        public bool InMatch => Partida;
        public bool WindowShown => Janela;
        public string Busy => Ocupado;
        /// <summary>O que acontece enquanto o motor espera pela vez (uma partida que começa, por exemplo).</summary>
        public Action AoPausar;
        public Task Pause(TimeSpan t) { Ocupado = null; AoPausar?.Invoke(); return Task.CompletedTask; }
        public Task<bool> AskOnScreen(string title, string text) { Perguntas++; return Task.FromResult(Sim); }
        public bool Consola;
        /// <summary>A consola não diz nem que sim nem que não (servidor da Valve, sem console.log).</summary>
        public bool ConsolaCala;
        public bool? Confirms(AutoEvent e) => ConsolaCala ? null : Consola;
        /// <summary>Quando o CS2 entrou num servidor ou começou uma partida (null: não entrou).</summary>
        public DateTime? Entrou;
        public bool JoinedSince(DateTime at) => Entrou > at;
        /// <summary>Corre antes de cada passo (apagar a automação a meio da espera, por exemplo).</summary>
        public Action<AutoStep> AoCorrer;

        public (bool Ok, string Text) Check(string c, AutoSetup s, AutoEvent e) => c switch
        {
            AutoCatalog.Cs2Open => (Cs2, Cs2 ? "CS2 is open" : "CS2 isn't open"),
            AutoCatalog.Cs2Closed => (!Cs2, Cs2 ? "CS2 is open again" : "CS2 is still closed"),
            AutoCatalog.ServerInList => (InList, InList ? "The server is in your list" : "The server isn't in your list"),
            AutoCatalog.IdleReady => (IdleOk && s.Games.Count > 0, "games"),
            _ => (false, c),
        };

        public AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e)
        {
            Planos++;
            if (step.Action == NaoPode) return new(false, "no other account to rejoin with");
            return step.Action == AutoCatalog.Preset ? new((step.Preset ?? s.Preset) != null, "preset", NivelPreset) : new(true, step.Action);
        }

        public Task<AutoDone> Run(AutoStep step, AutoSetup s, AutoEvent e)
        {
            Feitos.Add(step.Action);
            AoCorrer?.Invoke(step);
            return Task.FromResult(new AutoDone(!Falha, step.Action));
        }
    }

    sealed class Relogio { public DateTime Agora = new(2026, 12, 5, 20, 0, 0); public DateTime Now() => Agora; }

    static AutoSetup Ban() => new() { Template = "ban", On = true, Agreed = true };
    static AutoSetup Laggy() => new() { Template = "laggy", On = true, Preset = Guid.NewGuid() };
    static AutoSetup Idle() => new() { Template = "idle", On = true, Games = [440, 570] };
    static AutoEvent Banido(DateTime at, string server = "192.0.2.44:27015") => new(AutoTrigger.Kicked, at) { Kick = KickKind.Ban, Server = server };

    public static void Run(Action<string, bool, string> check)
    {
        Catalogo(check);
        Modelos(check).GetAwaiter().GetResult();
        Limites(check).GetAwaiter().GetResult();
        Protecao(check).GetAwaiter().GetResult();
        TestarSemFazer(check).GetAwaiter().GetResult();
        Partida(check).GetAwaiter().GetResult();
        Registo(check);
        Definicoes(check);
        Escondidas(check);
        Pagina(check);
        Livres(check).GetAwaiter().GetResult();
        EsperaEPartida(check).GetAwaiter().GetResult();
        NaBandeja(check).GetAwaiter().GetResult();
    }

    // Teste real: "A match ends > Change IP" com a app na bandeja nunca corria ("needs your yes on screen, and the app was hidden") e
    // nada o dizia antes. A regra fica igual; a linha, o Edit e o "Turn on …?" passam a dizê-lo.
    static async Task NaBandeja(Action<string, bool, string> check)
    {
        static AutoSetup Uma(string id, AutoTrigger t, params string[] passos) => new() { Id = id, On = true, Agreed = true, Trigger = t, Steps = passos.Select(a => new AutoStepSetup { Action = a }).ToList() };
        var fimIp = AutoCatalog.Of(Uma("b1", AutoTrigger.MatchEnded, AutoCatalog.ChangeIp));
        var fimPreset = AutoCatalog.Of(Uma("b2", AutoTrigger.MatchEnded, AutoCatalog.Preset));
        var abreIp = AutoCatalog.Of(Uma("b3", AutoTrigger.Cs2Opened, AutoCatalog.ChangeIp));
        var fimAviso = AutoCatalog.Of(Uma("b4", AutoTrigger.MatchEnded, AutoCatalog.Notify));
        var comecaIp = AutoCatalog.Of(Uma("b5", AutoTrigger.MatchStarted, AutoCatalog.ChangeIp));
        check("Bandeja: pede a janela quem começa num fim de partida ou num ban e mexe na rede (IP, conta, preset); o resto não",
            AutoCatalog.NeedsWindow(fimIp) && AutoCatalog.NeedsWindow(fimPreset) && AutoCatalog.NeedsWindow(AutoCatalog.Find("ban"))
            && !AutoCatalog.NeedsWindow(abreIp) && !AutoCatalog.NeedsWindow(fimAviso) && !AutoCatalog.NeedsWindow(comecaIp) && !AutoCatalog.NeedsWindow(null), "");
        var nota = AutoCatalog.HiddenNote;
        check("Bandeja: a frase é curta e diz minimizada, bandeja e o sim no ecrã",
            nota.Length < 110 && nota.Contains("minimized") && nota.Contains("notification area") && nota.Contains("yes on screen") && !nota.Contains("account"), nota);
        foreach (var lang in new[] { "de", "es", "pl", "pt-BR", "ru", "tr" })
            check($"Bandeja: {lang} tem a frase", Loc.Load(lang).TryGetValue("If the app is minimized or in the notification area, it doesn't run: it needs your yes on screen.", out var v) && v.Length > 0, lang);
        check("Bandeja: o \"Turn on …?\" diz-o no fim só a quem precisa da janela",
            MainWindow.AutoWhatItDoes(fimIp, new AutoSetup()).EndsWith(nota) && MainWindow.AutoWhatItDoes(AutoCatalog.Find("ban"), new AutoSetup()).EndsWith(nota)
            && !MainWindow.AutoWhatItDoes(abreIp, new AutoSetup()).Contains(nota), MainWindow.AutoWhatItDoes(fimIp, new AutoSetup()));
        var linha = string.Concat(MainWindow.RowParts(fimIp, new AutoSetup(), _ => null).Select(x => x.Text));
        check("Bandeja: a linha da automação diz-o depois da frase; a frase do Log fica igual",
            linha.EndsWith(". " + nota) && !string.Concat(AutoCatalog.Describe(fimIp, new AutoSetup(), _ => null).Select(x => x.Text)).Contains(nota)
            && !string.Concat(MainWindow.RowParts(abreIp, new AutoSetup(), _ => null).Select(x => x.Text)).Contains(nota), linha);
        var x = Src("MainWindow.xaml");
        var ed = Src("Views", "MainWindow.AutomationEdit.cs");
        check("Bandeja: o Edit mostra-o numa linha de aviso, como a do corte da ligação",
            x.Contains("x:Name=\"AutoEdHiddenBox\"") && x.Contains("x:Name=\"AutoEdHidden\"")
            && x.IndexOf("x:Name=\"AutoEdAsks\"", StringComparison.Ordinal) < x.IndexOf("x:Name=\"AutoEdHiddenBox\"", StringComparison.Ordinal)
            && ed.Contains("AutoEdHiddenBox.Visibility = AutoCatalog.NeedsWindow(t) ? Visibility.Visible : Visibility.Collapsed;")
            && ed.Contains("Parts = RowParts(t, s, PresetName, AccountName),"), "");

        // A regra não mudou: escondida, sem nada que confirme o fim, a mudança de IP não corre nem pergunta
        var r = new Relogio();
        var w = new Mundo { ConsolaCala = true, Janela = false };
        var e = new AutoEngine(w, r.Now);
        var runs = await e.Raise(new AutoEvent(AutoTrigger.MatchEnded, r.Agora) { Unverified = true }, [Uma("b6", AutoTrigger.MatchEnded, AutoCatalog.ChangeIp)]);
        check("Bandeja: a regra fica: escondida, o fim de partida só do GSI não muda o IP nem pergunta",
            w.Feitos.Count == 0 && w.Perguntas == 0 && runs.Single().Plain.Contains("the app was hidden"), runs.FirstOrDefault()?.Plain);
    }

    // Uma corrida que espera não sobrevive à automação apagada; a partida lê-se outra vez antes de cortar; o orçamento de IP conta
    // passos; o fim de partida que nada confirma pede o sim; "Next account" falhado conta; Testar lê o sim verdadeiro
    static async Task EsperaEPartida(Action<string, bool, string> check)
    {
        var r = new Relogio();

        // Apagar (ou guardar, ou repor) durante a espera: a corrida antiga não faz o passo seguinte
        var lista = new List<AutoSetup>();
        var apagar = new AutoSetup { Id = "d1", On = true, Trigger = AutoTrigger.Cs2Opened, Steps = [new() { Action = AutoCatalog.Wait, Minutes = 2 }, new() { Action = AutoCatalog.Notify }] };
        lista.Add(apagar);
        var w = new Mundo(); var e = new AutoEngine(w, r.Now);
        w.AoCorrer = step => { if (step.Action == AutoCatalog.Wait) { lista.Remove(apagar); e.Reset(apagar.Key); } };
        var runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), lista.ToList());
        check("Espera: apagada durante a espera, o passo seguinte não corre e o registo diz porquê", w.Feitos.SequenceEqual(new[] { AutoCatalog.Wait })
            && runs.Single().End == RunEnd.NotRun && runs[0].Result.Contains("changed or deleted"), runs.FirstOrDefault()?.Plain);
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [new AutoSetup { Id = "d2", On = true, Trigger = AutoTrigger.Cs2Opened, Steps = [new() { Action = AutoCatalog.Wait, Minutes = 2 }, new() { Action = AutoCatalog.Notify }] }]);
        check("Espera: sem mexer nela, corre até ao fim", w.Feitos.SequenceEqual(new[] { AutoCatalog.Wait, AutoCatalog.Notify }) && runs.Single().End == RunEnd.Done, runs.FirstOrDefault()?.Plain);
        var ed = Src("Views", "MainWindow.AutomationEdit.cs");
        check("Espera: apagar, repor e guardar chamam o Reset do motor (que para a corrida antiga)",
            ed.Contains("AutoSetups.Remove(s);\n        Auto.Reset(s.Key);") && ed.Contains("if (i >= 0) AutoSetups[i] = fresh; else AutoSetups.Add(fresh);\n        Auto.Reset(s.Key);")
            && ed.Contains("if (i >= 0) AutoSetups[i] = d; else AutoSetups.Add(d);\n        Auto.Reset(d.Key);"), "");

        // A partida começa enquanto a mudança de IP espera pela vez de outro comando: não corre
        AutoSetup Ip(string id, AutoTrigger t, params string[] passos) => new() { Id = id, On = true, Agreed = true, Trigger = t, Steps = passos.Select(a => new AutoStepSetup { Action = a, Minutes = a == AutoCatalog.Wait ? 1 : null }).ToList() };
        w = new Mundo { Ocupado = "Join" }; e = new AutoEngine(w, r.Now);
        w.AoPausar = () => w.Partida = true;
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [Ip("p1", AutoTrigger.Cs2Opened, AutoCatalog.ChangeIp)]);
        check("Partida: começou enquanto esperava pela vez, a mudança de IP não corre", w.Feitos.Count == 0 && runs.Single().Result.Contains("you're in a match"), runs.FirstOrDefault()?.Plain);

        // Expulso, espera, e entretanto entrou noutro servidor: a exceção do kick já não vale
        w = new Mundo { Partida = true }; e = new AutoEngine(w, r.Now);
        w.AoCorrer = step => { if (step.Action == AutoCatalog.Wait) w.Entrou = r.Agora.AddSeconds(40); };
        runs = await e.Raise(Banido(r.Agora), [Ip("k1", AutoTrigger.Kicked, AutoCatalog.Wait, AutoCatalog.ChangeIp)]);
        check("Partida: depois do kick e da espera, já noutro servidor, a mudança de IP não corre", w.Feitos.SequenceEqual(new[] { AutoCatalog.Wait })
            && runs.Single().Result.Contains("you're in a match"), runs.FirstOrDefault()?.Plain);
        w = new Mundo { Partida = true }; e = new AutoEngine(w, r.Now);
        runs = await e.Raise(Banido(r.Agora), [Ip("k2", AutoTrigger.Kicked, AutoCatalog.Wait, AutoCatalog.ChangeIp)]);
        check("Partida: depois do kick e da espera, sem entrar noutro, corre como antes", w.Feitos.SequenceEqual(new[] { AutoCatalog.Wait, AutoCatalog.ChangeIp }), runs.FirstOrDefault()?.Plain);
        check("Partida: a janela marca a entrada num servidor e o início de uma partida", Src("Views", "MainWindow.Kick.cs").Contains("if (Cs2Console.IsJoin(line)) _joinedAt = DateTime.Now;")
            && Src("Views", "MainWindow.GameState.cs").Contains("_matchSince = DateTime.UtcNow;\n                _joinedAt = DateTime.Now;")
            && Src("Views", "MainWindow.Automation.cs").Contains("public bool JoinedSince(DateTime at) => w._joinedAt > at;"), "");

        // Orçamento de IP: conta cada passo que muda o IP quando começa, não a automação
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [Ip("b1", AutoTrigger.Cs2Opened, AutoCatalog.ChangeIp, AutoCatalog.ChangeIp, AutoCatalog.ChangeIp, AutoCatalog.ChangeIp)]);
        check("Orçamento: quatro passos de IP numa automação, só três correm em 10 min", w.Feitos.Count(x => x == AutoCatalog.ChangeIp) == 3
            && runs.Single().Result.Contains("changed the IP 3 times"), runs.FirstOrDefault()?.Plain);
        w = new Mundo { NaoPode = AutoCatalog.ChangeIp }; e = new AutoEngine(w, r.Now);
        await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [Ip("b2", AutoTrigger.Cs2Opened, AutoCatalog.Notify, AutoCatalog.ChangeIp)]);
        w.NaoPode = null;
        await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora.AddSeconds(5)), [Ip("b3", AutoTrigger.Cs2Opened, AutoCatalog.ChangeIp), Ip("b4", AutoTrigger.Cs2Opened, AutoCatalog.ChangeIp), Ip("b5", AutoTrigger.Cs2Opened, AutoCatalog.ChangeIp)]);
        check("Orçamento: um passo de IP que nunca começou não gasta", w.Feitos.Count(x => x == AutoCatalog.ChangeIp) == 3, string.Join(",", w.Feitos));

        // Fim de partida que só o GSI disse, com o CS2 aberto e a consola sem servidor: pede o sim no ecrã
        var fim = new AutoEvent(AutoTrigger.MatchEnded, r.Agora) { Unverified = true };
        w = new Mundo { ConsolaCala = true, Sim = false }; e = new AutoEngine(w, r.Now);
        runs = await e.Raise(fim, [Ip("f1", AutoTrigger.MatchEnded, AutoCatalog.ChangeIp)]);
        check("Fim de partida por confirmar: pergunta no ecrã e, com um não, não muda o IP", w.Feitos.Count == 0 && w.Perguntas == 1 && runs.Single().Result.Contains("you said no"), runs.FirstOrDefault()?.Plain);
        w.Sim = true;
        await e.Raise(fim with { At = r.Agora.AddMinutes(1) }, [Ip("f1", AutoTrigger.MatchEnded, AutoCatalog.ChangeIp)]);
        check("Fim de partida por confirmar: com o sim, corre", w.Feitos.SequenceEqual(new[] { AutoCatalog.ChangeIp }) && w.Perguntas == 2, string.Join(",", w.Feitos));
        w = new Mundo { ConsolaCala = true, Janela = false }; e = new AutoEngine(w, r.Now);
        runs = await e.Raise(fim, [Ip("f2", AutoTrigger.MatchEnded, AutoCatalog.ChangeIp)]);
        check("Fim de partida por confirmar: com a app escondida não corre", w.Feitos.Count == 0 && w.Perguntas == 0 && runs.Single().Result.Contains("yes on screen"), runs.FirstOrDefault()?.Plain);
        w = new Mundo { Consola = true }; e = new AutoEngine(w, r.Now);
        await e.Raise(fim, [Ip("f3", AutoTrigger.MatchEnded, AutoCatalog.ChangeIp)]);
        check("Fim de partida provado (o CS2 fechou): corre sem perguntar", w.Feitos.SequenceEqual(new[] { AutoCatalog.ChangeIp }) && w.Perguntas == 0, string.Join(",", w.Feitos));

        // "Next account" que falha conta como falha (3 seguidas param a automação)
        var auto = Src("Views", "MainWindow.Automation.cs");
        check("Next account: o resultado da troca chega ao motor", Src("Views", "MainWindow.Accounts.cs").Contains("Task<bool> QuickSwitch(string from)")
            && auto.Contains("return await w.QuickSwitch(\"Automation\") ? new(true, Loc.T(\"Ran Next account (the Log has each step)\"))")
            && auto.Contains(": new(false, Loc.T(\"Next account didn't get there (the Log says why)\"));"), "");

        // Testar lê o sim que uma corrida a sério leria
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        var semSim = new AutoSetup { Id = "t1", Trigger = AutoTrigger.Cs2Opened, Steps = [new() { Action = AutoCatalog.ChangeIp }] };
        var tr = e.Test(semSim, new AutoEvent(AutoTrigger.Cs2Opened, r.Agora));
        check("Testar: uma que muda o IP sem o teu sim não diz Would run now, e mostra os passos", tr.End != RunEnd.Done && MainWindow.PreviewResult(tr).Contains("needs your yes")
            && tr.Lines.Any(l => l.Ok == null && l.Text.StartsWith("Would:")), tr.Plain);
        e = new AutoEngine(w, r.Now, fileTrusted: () => false);
        var deFicheiro = new AutoSetup { Id = "t2", On = true, Agreed = true, Trigger = AutoTrigger.Cs2Opened, Steps = [new() { Action = AutoCatalog.ChangeIp }] };
        var naoConta = e.Test(deFicheiro, new AutoEvent(AutoTrigger.Cs2Opened, r.Agora)).End;
        e.AgreedHere("t2");
        check("Testar: um sim de um ficheiro que qualquer programa escreve não conta; o dado nesta execução conta", naoConta != RunEnd.Done
            && e.Test(deFicheiro, new AutoEvent(AutoTrigger.Cs2Opened, r.Agora)).End == RunEnd.Done, naoConta.ToString());
        check("Testar: a janela já não dá um sim emprestado à cópia", !ed.Contains("CloneAuto(s, agreed: true)") && ed.Contains("var run = Auto.Test(s, AutoPretend(t, s));"), "");
    }

    // As tuas, livres: gatilho, condições (horas, dias, conta), passos e nome de cada uma; as de antes leem-se iguais
    static async Task Livres(Action<string, bool, string> check)
    {
        foreach (var velha in new[] { Ban(), Laggy(), Idle() })
        {
            var t = AutoCatalog.Find(velha.Template); var o = AutoCatalog.Of(velha);
            check($"Livres: a {velha.Template} sem mudanças corre como o modelo (gatilho, condições, passos, limites)", o.Id == t.Id && o.Name == t.Name && o.Trigger == t.Trigger
                && o.Conditions.SequenceEqual(t.Conditions) && o.Steps.SequenceEqual(t.Steps) && o.MinGap == t.MinGap && o.MaxPerHour == t.MaxPerHour && o.Closes == t.Closes && o.Level == t.Level, o.Id);
        }

        // Noites de fim de semana: quando o CS2 abre, só das 20:00 às 02:00 de sexta a domingo, avisa e aplica um preset
        var preset = Guid.NewGuid();
        AutoSetup Noite() => new()
        {
            Id = "a1", Name = "Evenings: regions near me", On = true, Trigger = AutoTrigger.Cs2Opened,
            Conditions = [AutoCatalog.TimeCondition(20 * 60, 2 * 60), AutoCatalog.DaysCondition([DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday])],
            Steps = [new() { Action = AutoCatalog.Notify }, new() { Action = AutoCatalog.Preset, Preset = preset }],
        };
        var w = new Mundo(); var r = new Relogio();   // sábado 20:00
        var e = new AutoEngine(w, r.Now);
        var runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [Noite()]);
        check("Livres: o teu gatilho (CS2 abre) com horas e dias certos corre os teus passos por ordem", w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify, AutoCatalog.Preset })
            && runs.Single().End == RunEnd.Done && runs[0].Id == "a1" && runs[0].Name == "Evenings: regions near me", runs.FirstOrDefault()?.Plain);
        check("Livres: o passo leva o seu próprio preset", AutoCatalog.Of(Noite()).Steps[1].Preset == preset, "");
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, new DateTime(2026, 12, 5, 15, 0, 0)), [Noite()]);
        check("Livres: fora das horas não corre, e o registo diz a hora", w.Feitos.Count == 0 && runs.Single().End == RunEnd.NotRun && runs[0].Result.Contains("not between 20:00"), runs.Single().Result);
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, new DateTime(2026, 12, 6, 1, 30, 0)), [Noite()]);
        check("Livres: das 20:00 às 02:00 passa a meia-noite (01:30 de domingo conta)", w.Feitos.Count == 2 && runs.Single().End == RunEnd.Done, runs.Single().Result);
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, new DateTime(2026, 12, 8, 21, 0, 0)), [Noite()]);
        check("Livres: numa terça não corre (dias)", w.Feitos.Count == 0 && runs.Single().Result.Contains("not one of its days"), runs.Single().Result);
        check("Livres: das 10:00 às 10:00 é o dia todo", AutoCatalog.CheckClock("time:1000-1000", new DateTime(2026, 12, 5, 3, 0, 0))?.Ok == true
            && AutoCatalog.CheckClock("time:0900-1700", new DateTime(2026, 12, 5, 17, 0, 0))?.Ok == false && AutoCatalog.CheckClock(AutoCatalog.Cs2Open, DateTime.Now) == null, "");
        check("Livres: outro gatilho não a corre", (await new AutoEngine(new Mundo(), r.Now).Raise(new AutoEvent(AutoTrigger.Cs2Closed, r.Agora) { Exit = Cs2Exit.Normal }, [Noite()])).Count == 0, "");

        // Gatilhos com opções: o ban também com kick normal; o CS2 fecha com erro; a troca de conta da app nunca conta
        var kick = new AutoSetup { Id = "a2", On = true, Trigger = AutoTrigger.Kicked, AnyKick = true, Steps = [new() { Action = AutoCatalog.Notify }] };
        var semKick = new AutoSetup { Id = "a3", On = true, Trigger = AutoTrigger.Kicked, Steps = [new() { Action = AutoCatalog.Notify }] };
        check("Livres: \"também um kick\" apanha o kick; sem ele só ban e VPN; servidor cheio nunca",
            AutoCatalog.Matches(AutoCatalog.Of(kick), Banido(r.Agora) with { Kick = KickKind.Kick }) && !AutoCatalog.Matches(AutoCatalog.Of(semKick), Banido(r.Agora) with { Kick = KickKind.Kick })
            && AutoCatalog.Matches(AutoCatalog.Of(semKick), Banido(r.Agora)) && !AutoCatalog.Matches(AutoCatalog.Of(kick), Banido(r.Agora) with { Kick = KickKind.Full }), "");
        var crash = new AutoSetup { Id = "a4", On = true, Trigger = AutoTrigger.Cs2Closed, Closes = CloseKind.Crash, Steps = [new() { Action = AutoCatalog.Notify }] };
        var qualquer = new AutoSetup { Id = "a5", On = true, Trigger = AutoTrigger.Cs2Closed, Steps = [new() { Action = AutoCatalog.Notify }] };
        AutoEvent Fecha(Cs2Exit x) => new(AutoTrigger.Cs2Closed, r.Agora) { Exit = x };
        check("Livres: CS2 fecha com erro só apanha o crash; qualquer fecho apanha os dois; a troca de conta da app nunca",
            AutoCatalog.Matches(AutoCatalog.Of(crash), Fecha(Cs2Exit.Crash)) && !AutoCatalog.Matches(AutoCatalog.Of(crash), Fecha(Cs2Exit.Normal))
            && AutoCatalog.Matches(AutoCatalog.Of(qualquer), Fecha(Cs2Exit.Normal)) && AutoCatalog.Matches(AutoCatalog.Of(qualquer), Fecha(Cs2Exit.Crash))
            && !AutoCatalog.Matches(AutoCatalog.Of(qualquer), Fecha(Cs2Exit.ByApp)) && !AutoCatalog.Matches(AutoCatalog.Of(crash), Fecha(Cs2Exit.ByApp)), "");
        var idleMudada = Idle(); idleMudada.Closes = CloseKind.Any;
        check("Livres: o Idle pode passar a contar também o crash", AutoCatalog.Matches(AutoCatalog.Of(idleMudada), Fecha(Cs2Exit.Crash)) && !AutoCatalog.Matches(AutoCatalog.Of(Idle()), Fecha(Cs2Exit.Crash)), "");

        // Depois de um "Wait", o gatilho lê-se outra vez (como o Idle de sempre)
        var espera = new AutoSetup { Id = "a6", On = true, Trigger = AutoTrigger.Cs2Closed, Steps = [new() { Action = AutoCatalog.Wait, Minutes = 5 }, new() { Action = AutoCatalog.IdleStop }] };
        var oe = AutoCatalog.Of(espera);
        check("Livres: depois de esperar, lê outra vez se o CS2 continua fechado; o primeiro passo não", oe.Steps[0].Recheck == null && oe.Steps[1].Recheck == AutoCatalog.Cs2Closed && oe.Steps[0].Minutes == 5, "");

        // Os passos que cortam a ligação: o mesmo sim e os mesmos limites que o ban de sempre
        var ip = new AutoSetup { Id = "a7", On = true, Trigger = AutoTrigger.Cs2Opened, Steps = [new() { Action = AutoCatalog.ChangeIp }] };
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [ip]);
        check("Livres: uma tua que muda o IP sem o teu sim não corre", w.Feitos.Count == 0 && runs.Single().Result.Contains("yes on screen") && AutoCatalog.Of(ip).Level == AutoLevel.CutsConnection && AutoCatalog.Of(ip).ChangesIp, runs.Single().Result);
        check("Livres: Change IP, Change IP and rejoin e Next account contam como trocas de IP e mexem na rede; Stop Idle não",
            new[] { AutoCatalog.ChangeIp, AutoCatalog.ChangeIpRejoin, AutoCatalog.NextAccount }.All(a => AutoCatalog.ChangesIp(a) && AutoCatalog.TouchesNetwork(a) && AutoCatalog.Actions[a] == AutoLevel.CutsConnection)
            && !AutoCatalog.ChangesIp(AutoCatalog.IdleStop) && AutoCatalog.Actions[AutoCatalog.IdleStop] == AutoLevel.Undoable, "");
        ip.Agreed = true; w.Partida = true;
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [ip]);
        check("Livres: com o sim, nunca a meio de uma partida", w.Feitos.Count == 0 && runs.Single().Result.Contains("match"), runs.Single().Result);

        // Duas tuas com o mesmo gatilho: cada uma com os seus limites
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        var a = new AutoSetup { Id = "b1", On = true, Trigger = AutoTrigger.Cs2Opened, Steps = [new() { Action = AutoCatalog.Notify }] };
        var b = new AutoSetup { Id = "b2", On = true, Trigger = AutoTrigger.Cs2Opened, Steps = [new() { Action = AutoCatalog.Notify }] };
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [a, b]);
        check("Livres: duas tuas com o mesmo gatilho correm as duas, cada uma no seu registo", runs.Count == 2 && runs.All(x => x.End == RunEnd.Done) && runs.Select(x => x.Id).SequenceEqual(new[] { "b1", "b2" }), "");
        var c = new AutoSetup { Id = "b3", On = true, Trigger = AutoTrigger.Cs2Opened, PerHour = 1, Steps = [new() { Action = AutoCatalog.Notify }] };
        await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [c]);
        r.Agora = r.Agora.AddMinutes(5);
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [c]);
        check("Livres: \"no máximo 1 vez por hora\" é teu", runs.Single().End == RunEnd.NotRun && runs[0].Result.Contains("in the last hour"), runs.Single().Result);

        // Um settings.json escrito à mão: o que esta versão não conhece fica de fora, nunca corre como outra coisa
        var mao = new AutoSetup
        {
            Id = "../../x", Name = "  " + new string('n', 90) + "\u0007 ", Trigger = (AutoTrigger)99, Closes = (CloseKind)7, PerHour = 500,
            Conditions = ["time:2500-0100", "days:9", "account:", "format-c", AutoCatalog.Cs2Open, AutoCatalog.Cs2Open, "time:0900-1700"],
            Steps = [new() { Action = "format-c" }, null, new() { Action = AutoCatalog.Wait, Minutes = 900 }, new() { Action = AutoCatalog.Notify }, new() { Action = AutoCatalog.Notify },
                new() { Action = AutoCatalog.Notify }, new() { Action = AutoCatalog.Notify }, new() { Action = AutoCatalog.Notify }, new() { Action = AutoCatalog.Idle, Games = [0, 10, 10] }],
        }.Clamp();
        check("Livres: à mão, só ficam ações e condições conhecidas, no máximo 5 passos e 6 condições, valores nos limites",
            mao.Id == null && mao.Name.Length == AutoSetup.MaxName && !mao.Name.Any(char.IsControl) && mao.Trigger == null && mao.Closes == null && mao.PerHour == 20
            && mao.Conditions.SequenceEqual(new[] { AutoCatalog.Cs2Open, "time:0900-1700" })
            && mao.Steps.Count == 5 && mao.Steps[0].Action == AutoCatalog.Wait && mao.Steps[0].Minutes == 30 && mao.Steps.All(s => AutoCatalog.Actions.ContainsKey(s.Action)), string.Join(",", mao.Conditions ?? []));
        check("Livres: sem passos ou sem gatilho nem modelo, não há nada para correr", AutoCatalog.Of(new AutoSetup { Id = "z", Trigger = AutoTrigger.Cs2Opened, Steps = [] }) == null
            && AutoCatalog.Of(new AutoSetup { Id = "z", Steps = [new() { Action = AutoCatalog.Notify }] }) == null
            && new AutoEngine(new Mundo(), r.Now).Test(new AutoSetup { Id = "z" }, new AutoEvent(AutoTrigger.Cs2Opened, r.Agora)).End == RunEnd.NotRun, "");

        // settings.json: as tuas vão e voltam; o Key (só de leitura) não vai para o ficheiro; um ficheiro de antes lê-se igual
        var json = JsonSerializer.Serialize(Noite());
        var volta = JsonSerializer.Deserialize<AutoSetup>(json);
        check("Livres: uma tua vai e volta do settings.json igual", volta.Key == "a1" && volta.Trigger == AutoTrigger.Cs2Opened && volta.Conditions.SequenceEqual(Noite().Conditions)
            && volta.Steps.Count == 2 && volta.Steps[1].Preset == preset && !json.Contains("\"Key\""), json);
        var antiga = JsonSerializer.Deserialize<AutoSetup>("{\"Template\":\"ban\",\"On\":true,\"Agreed\":true}");
        check("Livres: uma do settings.json de antes é o modelo de sempre", antiga.Key == "ban" && antiga.Steps == null && AutoCatalog.Of(antiga).Steps.SequenceEqual(AutoCatalog.Find("ban").Steps), "");
        var tame = System.Text.Json.Nodes.JsonNode.Parse("{\"Automations\":[{\"Id\":\"a1\",\"Trigger\":0,\"On\":true,\"Agreed\":true,\"Steps\":[{\"Action\":\"change-ip\"}]}]}").AsObject();
        check("Livres: uma cópia de outro sítio traz as tuas desligadas e sem o sim", SettingsBackup.AutomationsOff(tame) == 1
            && tame["Automations"][0]["On"].GetValue<bool>() == false && tame["Automations"][0]["Agreed"].GetValue<bool>() == false, "");

        // A frase de cada linha, feita das peças, com as partes que se mudam em negrito
        string Frase(AutoSetup s) => string.Concat(AutoCatalog.Describe(AutoCatalog.Of(s), s, _ => "Near me").Select(x => x.Text));
        check("Livres: a frase de uma tua diz quando, as condições e o que faz, por ordem, como se diz", Frase(Noite()) == "When CS2 opens between 20:00 and 02:00 on Fri, Sat, Sun: warn me, then use the preset Near me.", Frase(Noite()));
        check("Livres: a frase das de sempre sai das mesmas peças", Frase(Ban()) == "When you're banned or blocked as a VPN on a server in your list: change IP & rejoin."
            && Frase(Idle()) == "When CS2 closes with no error: wait 2 min, then start idling 2 games."
            && Frase(Laggy()) == "When the phone's ping stays at 80 ms or more for 1 min while CS2 is open: warn me, then after the match use the preset Near me.", Frase(Laggy()));
        check("Livres: na frase, só o que se escolhe fica mais claro", AutoCatalog.Describe(AutoCatalog.Of(Noite()), Noite(), _ => "x").Where(x => x.Strong).Select(x => x.Text)
            .SequenceEqual(new[] { "CS2 opens", "between 20:00 and 02:00", "on Fri, Sat, Sun", "warn me", "use the preset x" }), "");
        check("Livres: o dia todo e todos os dias não dizem nada na frase", AutoCatalog.CondPhrase("time:1000-1000") == null && AutoCatalog.CondPhrase("days:0,1,2,3,4,5,6") == null, "");

        // A noite é do dia em que começou: sexta das 20:00 às 02:00 apanha sábado à 01:00, e sábado à 01:00 não é "sábado"
        var sexta = new AutoSetup { Id = "n1", On = true, Trigger = AutoTrigger.Cs2Opened,
            Conditions = [AutoCatalog.TimeCondition(20 * 60, 2 * 60), AutoCatalog.DaysCondition([DayOfWeek.Friday])], Steps = [new() { Action = AutoCatalog.Notify }] };
        var sabado = new AutoSetup { Id = "n2", On = true, Trigger = AutoTrigger.Cs2Opened,
            Conditions = [AutoCatalog.TimeCondition(20 * 60, 2 * 60), AutoCatalog.DaysCondition([DayOfWeek.Saturday])], Steps = [new() { Action = AutoCatalog.Notify }] };
        var sabado1h = new DateTime(2026, 12, 5, 1, 0, 0);   // sábado 01:00
        runs = await new AutoEngine(new Mundo(), r.Now).Raise(new AutoEvent(AutoTrigger.Cs2Opened, sabado1h), [sexta, sabado]);
        check("Livres: depois da meia-noite conta o dia em que a noite começou", runs.Single(x => x.Id == "n1").End == RunEnd.Done && runs.Single(x => x.Id == "n2").End == RunEnd.NotRun
            && runs.Single(x => x.Id == "n2").Result.Contains("Friday night"), runs.Single(x => x.Id == "n2").Result);
        runs = await new AutoEngine(new Mundo(), r.Now).Raise(new AutoEvent(AutoTrigger.Cs2Opened, new DateTime(2026, 12, 5, 21, 0, 0)), [sexta, sabado]);
        check("Livres: às 21:00 de sábado é sábado", runs.Single(x => x.Id == "n2").End == RunEnd.Done && runs.Single(x => x.Id == "n1").End == RunEnd.NotRun, "");

        // Duas que mudam o preset ao mesmo tempo: o editor diz qual fica
        var outra = new AutoSetup { Id = "p2", On = true, Trigger = AutoTrigger.Cs2Opened, Steps = [new() { Action = AutoCatalog.Preset, Preset = preset }] };
        var antes = MainWindow.PresetClash(Noite(), 5, "Evenings", [("Other", AutoCatalog.Of(outra), 2, 2)], null);
        var depois = MainWindow.PresetClash(Noite(), 1, "Evenings", [("Other", AutoCatalog.Of(outra), 2, 2)], null);
        check("Livres: o editor avisa quando outra muda o preset no mesmo momento e diz qual fica (a mais abaixo na lista)",
            antes == "Other also changes the region preset at the same moment. Yours run in the order of this list, so the preset of Evenings stays."
            && depois?.EndsWith("so the preset of Other stays.") == true, antes);
        check("Livres: com o preset da Regions ao abrir o CS2, diz que a ordem pode variar e como evitar",
            MainWindow.PresetClash(Noite(), 0, "Evenings", [], "Region preset when CS2 opens")?.Contains("which one comes last can vary: turn one off, or pick the same preset in both") == true
            && MainWindow.PresetClash(Noite(), 0, "Evenings", [("Ban", AutoCatalog.Of(Ban()), 1, 2)], null) == null
            && MainWindow.PresetClash(Ban(), 0, "Ban", [("Other", AutoCatalog.Of(outra), 1, 2)], "x") == null, "");
        // Uma ligada mas parada depois de falhas seguidas não corre: não entra no aviso nem fica como a que vence
        var parada = new AutoSetup { Id = "p3", On = true, Paused = true, Trigger = AutoTrigger.Cs2Opened, Steps = [new() { Action = AutoCatalog.Preset, Preset = preset }] };
        var desligada = new AutoSetup { Id = "p4", On = false, Trigger = AutoTrigger.Cs2Opened, Steps = [new() { Action = AutoCatalog.Preset, Preset = preset }] };
        check("Livres: o aviso de preset ignora as paradas depois de falhas seguidas, as desligadas e a própria",
            MainWindow.ClashCounts(outra, "x") && !MainWindow.ClashCounts(parada, "x") && !MainWindow.ClashCounts(desligada, "x") && !MainWindow.ClashCounts(outra, outra.Key)
            && Src("Views", "MainWindow.AutomationEdit.cs").Contains(".Where(x => ClashCounts(x.s, d.Key))"), "");

        // O teste que não correria não diz "Would warn you": os passos vão para "Steps that would be skipped"
        var naoCorre = new AutoEngine(new Mundo { Cs2 = false }, r.Now).Test(Laggy(), new AutoEvent(AutoTrigger.LinkSample, r.Agora) { PingMs = 80 });
        var passos = MainWindow.TestSteps(naoCorre);
        var corre = MainWindow.TestSteps(new AutoEngine(new Mundo(), r.Now).Test(Laggy(), new AutoEvent(AutoTrigger.LinkSample, r.Agora) { PingMs = 80 }));
        check("Livres: no teste que não corre, os passos ficam em Steps that would be skipped, sem Would:",
            naoCorre.End == RunEnd.NotRun && passos.Contains("Steps that would be skipped:") && passos.Contains("✗ CS2 isn't open") && !passos.Any(p => p.Contains("Would:"))
            && !corre.Contains("Steps that would be skipped:") && corre.Any(p => p.StartsWith("› Would:")), string.Join(" | ", passos));
        // Um passo que falha a meio: os anteriores correm de verdade (o Idle com o CS2 aberto espera os 2 min e só não liga), só os
        // seguintes se saltam
        var meio = MainWindow.TestSteps(new AutoEngine(new Mundo { Cs2 = true }, r.Now).Test(Idle(), new AutoEvent(AutoTrigger.Cs2Closed, r.Agora) { Exit = Cs2Exit.Normal }));
        int Em(string x) => meio.IndexOf(x);
        check("Livres: no teste, os passos antes do que falha ficam em Steps that would still run first, só os seguintes em Steps that would be skipped",
            Em("Steps that would still run first:") >= 0 && Em("› Wait") == Em("Steps that would still run first:") + 1
            && Em("Steps that would be skipped:") > Em("› Wait") && Em("› Idle") == Em("Steps that would be skipped:") + 1
            && meio.Contains("✗ Read again before the next step: CS2 is open again"), string.Join(" | ", meio));
        // Nada passa das condições: nenhum passo corre, todos se saltam (como antes)
        check("Livres: com uma condição falhada não há Steps that would still run first",
            !passos.Contains("Steps that would still run first:") && passos.Contains("Steps that would be skipped:"), string.Join(" | ", passos));

        // Conta: o SteamID, nunca o login; o texto diz qual
        check("Livres: a condição da conta diz em que conta a Steam está", MainWindow.AccountCheckText(true, "atlas", "atlas") == (true, "Steam is on atlas")
            && MainWindow.AccountCheckText(false, "nova", "atlas") == (false, "Steam is on nova, not atlas") && MainWindow.AccountCheckText(false, null, "atlas").Ok == false
            && AutoCatalog.KnownCondition("account:76561197960287930") && !AutoCatalog.KnownCondition("account:"), "");
    }

    static void Catalogo(Action<string, bool, string> check)
    {
        check("Automações: os 3 modelos da primeira parte (ban, laggy, idle)", AutoCatalog.Templates.Select(t => t.Id).SequenceEqual(new[] { "ban", "laggy", "idle" }), "");
        check("Automações: nenhum modelo baixa a proteção (nível abaixo de LowersProtection em todos os passos)",
            AutoCatalog.Templates.All(t => t.Steps.All(s => s.Level < AutoLevel.LowersProtection)), "");
        check("Automações: nenhuma ação do catálogo baixa a proteção nem é das proibidas (sair, apagar, chaves)",
            AutoCatalog.Actions.Values.All(l => l < AutoLevel.LowersProtection)
            && !AutoCatalog.Actions.Keys.Any(k => k.Contains("off") || k.Contains("sign") || k.Contains("delete") || k.Contains("remove") || k.Contains("key") || k.Contains("token")), string.Join(",", AutoCatalog.Actions.Keys));
        check("Automações: só o ban muda o IP; o seu nível é CutsConnection", AutoCatalog.Templates.Where(t => t.ChangesIp).Select(t => t.Id).SequenceEqual(new[] { "ban" })
            && AutoCatalog.Find("ban").Level == AutoLevel.CutsConnection && AutoCatalog.Find("laggy").Level == AutoLevel.Undoable && AutoCatalog.Find("idle").Level == AutoLevel.Undoable, "");
        check("Automações: o ban apanha ban e VPN, não kick nem servidor cheio", AutoCatalog.Matches(AutoCatalog.Find("ban"), Banido(DateTime.Now))
            && AutoCatalog.Matches(AutoCatalog.Find("ban"), Banido(DateTime.Now) with { Kick = KickKind.Vpn })
            && !AutoCatalog.Matches(AutoCatalog.Find("ban"), Banido(DateTime.Now) with { Kick = KickKind.Kick })
            && !AutoCatalog.Matches(AutoCatalog.Find("ban"), Banido(DateTime.Now) with { Kick = KickKind.Full }), "");
        check("Automações: o Idle só com o CS2 fechado por si sem erro (não crash, não fechado pela app)", AutoCatalog.Matches(AutoCatalog.Find("idle"), new(AutoTrigger.Cs2Closed, DateTime.Now) { Exit = Cs2Exit.Normal })
            && !AutoCatalog.Matches(AutoCatalog.Find("idle"), new(AutoTrigger.Cs2Closed, DateTime.Now) { Exit = Cs2Exit.Crash })
            && !AutoCatalog.Matches(AutoCatalog.Find("idle"), new(AutoTrigger.Cs2Closed, DateTime.Now) { Exit = Cs2Exit.ByApp }), "");
        check("Automações: como o CS2 fechou (pela app, sem erro, com erro ou sem código)", MainWindow.Cs2ExitOf(true, 0) == Cs2Exit.ByApp && MainWindow.Cs2ExitOf(false, 0) == Cs2Exit.Normal
            && MainWindow.Cs2ExitOf(false, -1073741819) == Cs2Exit.Crash && MainWindow.Cs2ExitOf(false, null) == Cs2Exit.Unknown, "");
        check("Automações: sem resposta nenhuma conta como acima de qualquer limite de ping", MainWindow.AutoPing(new LinkQuality(5, 5, 0, 0, "LTE")) == int.MaxValue
            && MainWindow.AutoPing(new LinkQuality(5, 0, 95, 4, "LTE")) == 95, "");
    }

    static async Task Modelos(Action<string, bool, string> check)
    {
        var w = new Mundo(); var r = new Relogio();
        var e = new AutoEngine(w, r.Now);
        var runs = await e.Raise(Banido(r.Agora), [Ban()]);
        check("Ban: com o servidor na lista corre Change IP & rejoin uma vez, e o registo diz porquê", w.Feitos.SequenceEqual(new[] { AutoCatalog.ChangeIpRejoin })
            && runs.Count == 1 && runs[0].End == RunEnd.Done && runs[0].When.Contains("192.0.2.44:27015") && runs[0].Lines.Any(l => l.Ok == true && l.Text.Contains("in your list")), runs.FirstOrDefault()?.Plain);

        w = new Mundo { InList = false }; e = new AutoEngine(w, r.Now);
        runs = await e.Raise(Banido(r.Agora), [Ban()]);
        check("Ban: servidor fora da lista não corre, e o registo diz a condição", w.Feitos.Count == 0 && runs[0].End == RunEnd.NotRun && runs[0].Result.Contains("isn't in your list"), runs[0].Result);

        w = new Mundo(); e = new AutoEngine(w, r.Now);
        runs = await e.Raise(Banido(r.Agora) with { Kick = KickKind.Kick }, [Ban()]);
        check("Ban: um kick não é dele (nem registo)", w.Feitos.Count == 0 && runs.Count == 0 && e.Trace.Runs.Count == 0, "");

        runs = await e.Raise(Banido(r.Agora), [Desligada(Ban())]);
        check("Ban: desligado não corre nem fica no registo", w.Feitos.Count == 0 && runs.Count == 0, "");

        // OfferRejoin: só se cala quando a automação vai mesmo correr
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        check("Pergunta depois do ban: sem automação ligada a app pergunta como antes", !e.WouldTake(Banido(r.Agora), []) && !e.WouldTake(Banido(r.Agora), [Desligada(Ban())]), "");
        check("Pergunta depois do ban: com a automação pronta, ela fica com o ban (sem registo nem contagem)", e.WouldTake(Banido(r.Agora), [Ban()]) && e.Trace.Runs.Count == 0, "");
        check("Pergunta depois do kick: a automação do ban não fica com ele", !e.WouldTake(Banido(r.Agora) with { Kick = KickKind.Kick }, [Ban()]), "");
        // Um ban sem outra conta para entrar: a automação não o pode fazer, por isso a pergunta da app fica
        var semConta = new AutoEngine(new Mundo { NaoPode = AutoCatalog.ChangeIpRejoin }, r.Now);
        check("Pergunta depois do ban: sem outra conta a automação não fica com ele (a pergunta volta)", !semConta.WouldTake(Banido(r.Agora), [Ban()]), "");
        var escondida = new AutoEngine(new Mundo { Janela = false }, r.Now);
        check("Pergunta depois do ban: lido do console.log com a app escondida, a automação não fica com ele",
            !escondida.WouldTake(Banido(r.Agora) with { NeedsYes = true }, [Ban()]) && escondida.WouldTake(Banido(r.Agora), [Ban()]), "");
        w.InList = false;
        check("Pergunta depois do ban: fora da lista a automação não fica com ele (a pergunta volta)", !e.WouldTake(Banido(r.Agora), [Ban()]), "");
        w.InList = true;
        await e.Raise(Banido(r.Agora), [Ban()]);
        r.Agora = r.Agora.AddSeconds(40);
        check("Pergunta depois do ban: presa pelo intervalo, a automação não fica com ele (a pergunta volta)", !e.WouldTake(Banido(r.Agora), [Ban()]), "");

        // Um "sim" guardado num settings.json que qualquer programa muda (pasta sem o DataLock) não é o teu: só o dado nesta corrida
        w = new Mundo(); r = new Relogio(); e = new AutoEngine(w, r.Now, fileTrusted: () => false);
        runs = await e.Raise(Banido(r.Agora), [Ban()]);
        check("Sim do ficheiro: com a pasta de dados aberta, um Agreed guardado não chega para mudar o IP", w.Feitos.Count == 0 && runs.Count == 1 && runs[0].End == RunEnd.NotRun
            && runs[0].Result.Contains("yes on screen"), runs.FirstOrDefault()?.Result);
        e.AgreedHere("ban");
        runs = await e.Raise(Banido(r.Agora), [Ban()]);
        check("Sim do ficheiro: depois do sim no ecrã nesta corrida, corre", w.Feitos.SequenceEqual(new[] { AutoCatalog.ChangeIpRejoin }) && runs[0].End == RunEnd.Done, runs.FirstOrDefault()?.Plain);

        // Uma cópia ou o settings.json da pasta antiga: as automações chegam desligadas e sem o sim
        var cop = System.Text.Json.Nodes.JsonNode.Parse("{\"Automations\":[{\"Template\":\"ban\",\"On\":true,\"Agreed\":true},{\"Template\":\"laggy\",\"on\":false,\"agreed\":true}]}").AsObject();
        var tame = SettingsBackup.Tame(cop);
        var lista = cop["Automations"].AsArray().Select(n => n.AsObject()).ToList();
        check("Cópia: as automações chegam desligadas e sem o sim (qualquer grafia), e o restauro diz quantas", tame.Automations == 1
            && lista.All(o => o.Count(kv => kv.Key.Equals("On", StringComparison.OrdinalIgnoreCase)) == 1 && o["On"]!.GetValue<bool>() == false
                && o.Count(kv => kv.Key.Equals("Agreed", StringComparison.OrdinalIgnoreCase)) == 1 && o["Agreed"]!.GetValue<bool>() == false), cop.ToJsonString());

        // Laggy: 80 ms durante 1 min com amostras de 30 s; não repete sem voltar abaixo
        w = new Mundo(); r = new Relogio(); e = new AutoEngine(w, r.Now);
        var s = Laggy();
        async Task Amostra(int ms) { await e.Raise(new AutoEvent(AutoTrigger.LinkSample, r.Agora) { PingMs = ms }, [s]); r.Agora = r.Agora.AddSeconds(30); }
        await Amostra(95); await Amostra(90);
        var antes = w.Feitos.Count;
        await Amostra(120);
        check("Laggy: dispara à 3.ª amostra alta (1 min), com o aviso e o preset", antes == 0 && w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify, AutoCatalog.Preset }), string.Join(",", w.Feitos));
        for (var i = 0; i < 6; i++) await Amostra(150);
        check("Laggy: com o ping sempre alto não volta a disparar (histerese)", w.Feitos.Count == 2, string.Join(",", w.Feitos));
        await Amostra(40); await Amostra(100); await Amostra(100); await Amostra(100);
        check("Laggy: depois de voltar abaixo, dispara outra vez passado 1 min alto", w.Feitos.Count == 4, string.Join(",", w.Feitos));
        w = new Mundo { Cs2 = false }; e = new AutoEngine(w, r.Now);
        s = Laggy();
        await Amostra(100); await Amostra(100); await Amostra(100);
        check("Laggy: com o CS2 fechado não corre (registo: CS2 isn't open)", w.Feitos.Count == 0 && e.Trace.Runs.Count == 1 && e.Trace.Runs[0].Result.Contains("CS2 isn't open"), e.Trace.Runs.FirstOrDefault()?.Result);
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        s = new AutoSetup { Template = "laggy", On = true };
        await Amostra(100); await Amostra(100); await Amostra(100);
        check("Laggy: sem preset escolhido avisa e diz no registo que o preset não foi feito", w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify })
            && e.Trace.Runs[0].Lines.Any(l => l.Ok == false && l.Text.Contains("preset")), e.Trace.Runs[0].Plain);

        // Idle: espera, relê o CS2, e só então liga
        w = new Mundo { Cs2 = false }; e = new AutoEngine(w, r.Now);
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Closed, r.Agora) { Exit = Cs2Exit.Normal }, [Idle()]);
        check("Idle: CS2 fechado sem erro: espera e liga o Idle", w.Feitos.SequenceEqual(new[] { AutoCatalog.Wait, AutoCatalog.Idle }) && runs[0].End == RunEnd.Done, string.Join(",", w.Feitos));
        w = new Mundo { Cs2 = false }; e = new AutoEngine(w, r.Now);
        var ws = new WorldThatOpens(w);
        e = new AutoEngine(ws, r.Now);
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Closed, r.Agora) { Exit = Cs2Exit.Normal }, [Idle()]);
        check("Idle: o CS2 abriu durante a espera: o Idle não liga, e o registo diz porquê", w.Feitos.SequenceEqual(new[] { AutoCatalog.Wait }) && runs[0].End == RunEnd.NotRun
            && runs[0].Lines.Any(l => l.Ok == false && l.Text.Contains("open again")), runs[0].Plain);
        // Desligar a automação durante os 2 min de espera: o Idle já não liga
        w = new Mundo { Cs2 = false };
        e = new AutoEngine(new DesligaNaEspera(w), r.Now);
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Closed, r.Agora) { Exit = Cs2Exit.Normal }, [Idle()]);
        check("Idle: desligada durante a espera, não liga o Idle e o registo diz porquê", w.Feitos.SequenceEqual(new[] { AutoCatalog.Wait }) && runs[0].End == RunEnd.NotRun
            && runs[0].Lines.Any(l => l.Ok == false && l.Text.Contains("turned it off")), runs[0].Plain);
        // Um minuto de ping alto com o CS2 fechado desarmava o gatilho até ao jogo seguinte (sem voltar abaixo do limite)
        w = new Mundo { Cs2 = false }; r = new Relogio(); e = new AutoEngine(w, r.Now);
        var sl = Laggy();
        for (var i = 0; i < 3; i++) { await e.Raise(new AutoEvent(AutoTrigger.LinkSample, r.Agora) { PingMs = 150 }, [sl]); r.Agora = r.Agora.AddSeconds(30); }
        w.Cs2 = true;
        await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [sl]);
        for (var i = 0; i < 3; i++) { await e.Raise(new AutoEvent(AutoTrigger.LinkSample, r.Agora) { PingMs = 150 }, [sl]); r.Agora = r.Agora.AddSeconds(30); }
        check("Laggy: ping alto com o CS2 fechado não desarma o gatilho para o jogo seguinte", w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify, AutoCatalog.Preset }), string.Join(",", w.Feitos));
        w = new Mundo { Cs2 = false }; e = new AutoEngine(w, r.Now);
        runs = await e.Raise(new AutoEvent(AutoTrigger.Cs2Closed, r.Agora) { Exit = Cs2Exit.Normal }, [new AutoSetup { Template = "idle", On = true }]);
        check("Idle: sem jogos escolhidos não corre", w.Feitos.Count == 0 && runs[0].End == RunEnd.NotRun, "");
    }

    /// <summary>Um mundo em que o CS2 volta a abrir durante o passo de esperar.</summary>
    sealed class WorldThatOpens(Mundo m) : IAutoWorld
    {
        public bool InMatch => m.InMatch;
        public bool WindowShown => m.WindowShown;
        public string Busy => m.Busy;
        public Task Pause(TimeSpan t) => m.Pause(t);
        public Task<bool> AskOnScreen(string title, string text) => m.AskOnScreen(title, text);
        public bool? Confirms(AutoEvent e) => m.Confirms(e);
        public bool JoinedSince(DateTime at) => m.JoinedSince(at);
        public (bool Ok, string Text) Check(string c, AutoSetup s, AutoEvent e) => m.Check(c, s, e);
        public AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e) => m.Plan(step, s, e);
        public async Task<AutoDone> Run(AutoStep step, AutoSetup s, AutoEvent e)
        {
            var d = await m.Run(step, s, e);
            if (step.Action == AutoCatalog.Wait) m.Cs2 = true;
            return d;
        }
    }

    /// <summary>Desliga a automação durante a espera (o botão na página Automações enquanto os 2 min correm).</summary>
    sealed class DesligaNaEspera(Mundo m) : IAutoWorld
    {
        public bool InMatch => m.InMatch;
        public bool WindowShown => m.WindowShown;
        public string Busy => m.Busy;
        public Task Pause(TimeSpan t) => m.Pause(t);
        public Task<bool> AskOnScreen(string title, string text) => m.AskOnScreen(title, text);
        public bool? Confirms(AutoEvent e) => m.Confirms(e);
        public bool JoinedSince(DateTime at) => m.JoinedSince(at);
        public (bool Ok, string Text) Check(string c, AutoSetup s, AutoEvent e) => m.Check(c, s, e);
        public AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e) => m.Plan(step, s, e);
        public async Task<AutoDone> Run(AutoStep step, AutoSetup s, AutoEvent e)
        {
            var d = await m.Run(step, s, e);
            if (step.Action == AutoCatalog.Wait) s.On = false;
            return d;
        }
    }

    static AutoSetup Desligada(AutoSetup s) { s.On = false; return s; }

    static async Task Limites(Action<string, bool, string> check)
    {
        var w = new Mundo(); var r = new Relogio();
        var e = new AutoEngine(w, r.Now);
        var s = Ban();
        await e.Raise(Banido(r.Agora), [s]);
        r.Agora = r.Agora.AddSeconds(90);
        var runs = await e.Raise(Banido(r.Agora), [s]);
        check("Limites: 90 s depois não corre (intervalo de 2 min), e o registo diz quanto falta", w.Feitos.Count == 1 && runs[0].End == RunEnd.NotRun && runs[0].Result.Contains("waits at least"), runs[0].Result);
        r.Agora = r.Agora.AddSeconds(40);
        await e.Raise(Banido(r.Agora), [s]);
        check("Limites: passados os 2 min corre outra vez", w.Feitos.Count == 2, "");

        // Orçamento de IP: 3 em 10 min, somando todas (aqui o mesmo modelo com o máximo por hora alto o bastante)
        for (var i = 0; i < 3; i++) { r.Agora = r.Agora.AddMinutes(2.5); await e.Raise(Banido(r.Agora), [s]); }
        var noOrcamento = w.Feitos.Count;
        check("Limites: a 4.ª troca de IP em 10 min não corre (orçamento partilhado)", noOrcamento == 3 && e.Trace.Runs[0].Result.Contains("changed the IP 3 times"), e.Trace.Runs[0].Result);

        // Máximo por hora: 6 para o ban
        w = new Mundo(); r = new Relogio(); e = new AutoEngine(w, r.Now);
        for (var i = 0; i < 9; i++) { await e.Raise(Banido(r.Agora), [s]); r.Agora = r.Agora.AddMinutes(4); }
        check("Limites: no máximo 6 por hora (com 4 min entre cada, para o orçamento não ser o motivo)", w.Feitos.Count <= 6
            && e.Trace.Runs.Any(x => x.Result.Contains("times in the last hour")), $"{w.Feitos.Count}");

        // Causa: o ban não é disparado por um evento que o próprio ban causou; cadeias de 3 param
        w = new Mundo(); r = new Relogio(); e = new AutoEngine(w, r.Now);
        await e.Raise(Banido(r.Agora), [s]);
        var outro = e.Stamp(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora.AddSeconds(10)));
        check("Ciclos: um evento até 30 s depois de uma corrida leva quem a causou", outro.CausedBy == "ban" && outro.Depth == 1, $"{outro.CausedBy} {outro.Depth}");
        check("Ciclos: passados os 30 s o evento já não é dela", e.Stamp(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora.AddMinutes(2))).CausedBy == null, "");
        r.Agora = r.Agora.AddMinutes(5);
        var proprio =await e.Raise(Banido(r.Agora) with { CausedBy = "ban", Depth = 1 }, [s]);
        check("Ciclos: um evento causado pela própria automação não a dispara", w.Feitos.Count == 1 && proprio[0].Result.Contains("its own run"), proprio[0].Result);
        var cadeia = await e.Raise(Banido(r.Agora) with { CausedBy = "laggy", Depth = 3 }, [s]);
        check("Ciclos: a 4.ª automação numa cadeia não corre", w.Feitos.Count == 1 && cadeia[0].Result.Contains("in a row already"), cadeia[0].Result);

        // Disjuntor: 3 falhas seguidas param; só volta quando a pessoa a liga
        w = new Mundo { Falha = true }; r = new Relogio(); e = new AutoEngine(w, r.Now);
        var guardou = 0; e.Changed += () => guardou++;
        s = Ban();
        for (var i = 0; i < 3; i++) { await e.Raise(Banido(r.Agora), [s]); r.Agora = r.Agora.AddMinutes(11); }
        check("Disjuntor: 3 falhas seguidas param a automação e guardam", s.Paused && guardou == 1, $"{s.Paused} {guardou}");
        w.Falha = false;
        await e.Raise(Banido(r.Agora), [s]);
        check("Disjuntor: parada não corre sozinha", w.Feitos.Count == 3 && e.Trace.Runs[0].Result.Contains("failures in a row"), e.Trace.Runs[0].Result);
        s.Paused = false; e.Reset("ban"); r.Agora = r.Agora.AddMinutes(11);
        await e.Raise(Banido(r.Agora), [s]);
        check("Disjuntor: ligada outra vez corre", w.Feitos.Count == 4 && e.Trace.Runs[0].End == RunEnd.Done, "");

        // Ocupado: um comando teu corre primeiro; a automação espera até 30 s e nunca o para
        w = new Mundo { Ocupado = "Join" }; r = new Relogio(); e = new AutoEngine(w, r.Now);
        await e.Raise(Banido(r.Agora), [s]);
        check("Ocupado: com um comando teu a correr a automação espera a vez e corre depois", w.Feitos.Count == 1 && e.Trace.Runs[0].End == RunEnd.Done, e.Trace.Runs[0].Plain);
        var sempre = new SempreOcupado(new Mundo());
        e = new AutoEngine(sempre, r.Now);
        await e.Raise(Banido(r.Agora), [s]);
        check("Ocupado: passados 30 s sem vez não corre, e diz o que estava a correr", sempre.M.Feitos.Count == 0 && e.Trace.Runs[0].End == RunEnd.NotRun
            && e.Trace.Runs[0].Lines.Any(l => l.Text.Contains("Join was running")), e.Trace.Runs[0].Plain);
        check("Ocupado: o motor nunca chama outro caminho que pare um comando (só Busy e Pause)", !Src("Core", "Automation", "AutoEngine.cs").Contains("TakeOver"), "");
    }

    sealed class SempreOcupado(Mundo m) : IAutoWorld
    {
        public Mundo M => m;
        public bool InMatch => false;
        public bool WindowShown => true;
        public string Busy => "Join";
        public Task Pause(TimeSpan t) => Task.CompletedTask;
        public Task<bool> AskOnScreen(string title, string text) => Task.FromResult(true);
        public bool? Confirms(AutoEvent e) => false;
        public bool JoinedSince(DateTime at) => false;
        public (bool Ok, string Text) Check(string c, AutoSetup s, AutoEvent e) => m.Check(c, s, e);
        public AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e) => m.Plan(step, s, e);
        public Task<AutoDone> Run(AutoStep step, AutoSetup s, AutoEvent e) => m.Run(step, s, e);
    }

    static async Task Protecao(Action<string, bool, string> check)
    {
        var r = new Relogio();
        async Task<(Mundo, List<AutoRun>)> PresetQueBaixa(bool janela, bool sim)
        {
            var w = new Mundo { NivelPreset = AutoLevel.LowersProtection, Janela = janela, Sim = sim };
            var e = new AutoEngine(w, r.Now);
            var s = Laggy();
            var runs = new List<AutoRun>();
            for (var i = 0; i < 3; i++) { runs = await e.Raise(new AutoEvent(AutoTrigger.LinkSample, r.Agora.AddSeconds(30 * i)) { PingMs = 200 }, [s]); }
            return (w, runs);
        }
        var (w1, r1) = await PresetQueBaixa(janela: false, sim: true);
        check("Proteção: um passo que baixa a proteção não corre com a janela escondida (nem pergunta)", !w1.Feitos.Contains(AutoCatalog.Preset) && w1.Perguntas == 0
            && r1[0].Lines.Any(l => l.Ok == false && l.Text.Contains("hidden")), r1.FirstOrDefault()?.Plain);
        var (w2, r2) = await PresetQueBaixa(janela: true, sim: false);
        check("Proteção: com a janela à vista pergunta no ecrã; sem o sim não faz", !w2.Feitos.Contains(AutoCatalog.Preset) && w2.Perguntas == 1
            && r2[0].Lines.Any(l => l.Text.Contains("said no")), r2.FirstOrDefault()?.Plain);
        var (w3, _) = await PresetQueBaixa(janela: true, sim: true);
        check("Proteção: só com o sim no ecrã o passo corre", w3.Feitos.Contains(AutoCatalog.Preset) && w3.Perguntas == 1, "");
        var (w4, _) = await PresetQueBaixa(janela: true, sim: true);
        check("Proteção: pergunta em cada corrida, não guarda o sim", w4.Perguntas == 1 && w3.Perguntas == 1, "");

        check("Proteção: um preset que deixa todas as regiões ligadas conta como baixar a proteção", MainWindow.PresetLowers(new RegionPreset(Guid.NewGuid(), "All", [], null))
            && !MainWindow.PresetLowers(new RegionPreset(Guid.NewGuid(), "EU", ["sgp"], null)) && !MainWindow.PresetLowers(new RegionPreset(Guid.NewGuid(), "Madrid", [], ["mad"])), "");
        // Ataque/acaso: um preset que bloqueava só regiões que saíram da lista da Valve, resolvido hoje, não bloqueia nada
        var hoje = new List<RegionInfo> { new("fra", "Frankfurt", "EU", "DE", "Europe", [], []), new("mad", "Madrid", "EU", "ES", "Europe", [], []) };
        check("Proteção: um preset que fica vazio depois de resolvido também conta como baixar a proteção",
            MainWindow.PresetLowers(new RegionPreset(Guid.NewGuid(), "Velho", ["xyz"], null), hoje) && !MainWindow.PresetLowers(new RegionPreset(Guid.NewGuid(), "EU", ["mad"], null), hoje), "");

        // A mudança de IP pede o sim ao ligar: um settings.json editado à mão com On sem Agreed não corre
        var w = new Mundo(); var en = new AutoEngine(w, r.Now);
        var runs = await en.Raise(Banido(r.Agora), [new AutoSetup { Template = "ban", On = true }]);
        check("Proteção: o ban sem o sim do ecrã (Agreed) não corre, mesmo ligado no ficheiro", w.Feitos.Count == 0 && runs[0].Result.Contains("needs your yes"), runs[0].Result);
        var src = Src("Views", "MainWindow.Automation.cs");
        var liga = Src("Views", "MainWindow.AutomationEdit.cs");
        // MovesServer fica abaixo de CutsConnection: o mesmo sim cobre mudar de servidor e mudar o IP
        check("Proteção: ligar uma automação que muda o IP passa por Ask com o que vai fazer", liga.Contains("t.Level >= AutoLevel.MovesServer && !await Ask(Loc.F(\"Turn on {0}?\", AutoName(s)), AutoWhatItDoes(t, s)")
            && liga.Contains("s.Agreed = t.Level >= AutoLevel.MovesServer || s.Agreed") && AutoLevel.MovesServer < AutoLevel.CutsConnection, "");
        check("Proteção: com a proteção desligada e a janela escondida o Change IP & rejoin da automação não corre (pediria para ligar)",
            src.Contains("asks && !(IsVisible && WindowState != WindowState.Minimized) && !e.Pretend"), "");
        check("Proteção: o iPhone (IP à mão) fica de fora, como no atalho", src.Contains("RejoinHotkeyRefused(IphoneByHand"), "");
        check("Proteção: as ações da janela não desligam a proteção nem mudam o modo",
            !src.Contains("TurnProtectionOff") && !src.Contains("SetMode(") && !src.Contains("Restore_Click") && !src.Contains("AllowAll"), "");
    }

    static async Task TestarSemFazer(Action<string, bool, string> check)
    {
        var r = new Relogio();
        foreach (var t in AutoCatalog.Templates)
        {
            var w = new Mundo { Cs2 = t.Id != "idle" };
            var e = new AutoEngine(w, r.Now);
            var s = t.Id switch { "ban" => Ban(), "laggy" => Laggy(), _ => Idle() };
            var run = e.Test(s, new AutoEvent(t.Trigger, r.Agora) { Kick = KickKind.Ban, Exit = Cs2Exit.Normal, PingMs = 100 });
            check($"Testar sem fazer ({t.Id}): nada feito, nada perguntado, tudo planeado", w.Feitos.Count == 0 && w.Perguntas == 0 && w.Planos == t.Steps.Length
                && run.Test && run.Result == "No changes made." && run.Lines.Any(l => l.Text.StartsWith("Would")), run.Plain);
            check($"Testar sem fazer ({t.Id}): não conta para os limites nem é a última corrida", e.Trace.Last(t.Id) == null
                && e.WouldTake(t.Id == "ban" ? Banido(r.Agora) : new AutoEvent(AutoTrigger.MatchEnded, r.Agora), [s]) == (t.Id == "ban"), "");
        }
        var wl = new Mundo { NivelPreset = AutoLevel.LowersProtection };
        var el = new AutoEngine(wl, r.Now);
        var rl = el.Test(Laggy(), new AutoEvent(AutoTrigger.LinkSample, r.Agora) { PingMs = 100 });
        check("Testar sem fazer: um passo que baixaria a proteção diz que perguntaria, sem perguntar", wl.Perguntas == 0 && rl.Lines.Any(l => l.Text.Contains("ask you on screen")), rl.Plain);
        var wc = new Mundo { InList = false };
        var ec = new AutoEngine(wc, r.Now);
        var rc = ec.Test(Ban(), Banido(r.Agora));
        check("Testar sem fazer: diz a condição que falta", rc.End == RunEnd.NotRun && rc.Lines.Any(l => l.Ok == false && l.Text.Contains("isn't in your list")), rc.Plain);
        var bom = new AutoEngine(new Mundo(), r.Now).Test(Ban(), Banido(r.Agora));
        check("Testar sem fazer: o ✓ é só para o que foi lido; os passos (o que faria) ficam sempre com um ponto",
            rc.Lines.Any(l => l.Text.StartsWith("Would:")) && rc.Lines.Concat(bom.Lines).Where(l => l.Text.StartsWith("Would:")).All(l => l.Ok == null)
            && bom.Lines.Any(l => l.Ok == true && l.Text.Contains("in your list")), rc.Plain);
        check("Testar sem fazer: a última linha diz se correria agora e, se não, porquê", MainWindow.PreviewResult(rc) == "Wouldn't run now: The server isn't in your list."
            && MainWindow.PreviewResult(bom) == "Would run now.", MainWindow.PreviewResult(rc));
        var pag = Src("Views", "MainWindow.Automation.cs");
        var ed = Src("Views", "MainWindow.AutomationEdit.cs");
        check("Testar sem fazer: nunca entra em What happened nem no Copy, e a caixa começa por dizer que é só um teste",
            pag.Contains("_autoTrace.Runs.Where(r => !r.Test).Take(40)) _autoRows.Add") && pag.Contains("_autoTrace.Runs.Where(r => !r.Test).Take(40).Select(r => r.Plain)")
            && pag.Contains("Loc.T(\"Only a test, nothing changed.\")") && ed.Contains("var lines = new List<string> { PreviewResult(run), Loc.F(\"If {0} now:\"")
            && ed.Contains("lines.Add(Loc.T(\"Only a test: nothing changed.\"));"), "");
        check("What happened: logo a seguir às tuas, as últimas 5 e Show all",
            Regex.IsMatch(Src("MainWindow.xaml"), "x:Name=\"AutoMineBelow\"[\\s\\S]{0,400}What happened[\\s\\S]*Built-in automations") && MainWindow.HistoryShown == 5
            && pag.Contains("_autoHistoryAll ? _autoRows : _autoRows.Take(HistoryShown).ToList()"), "");
        var xp = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "MainWindow.xaml"));
        check("Testar sem fazer: a caixa tem cantos de 8 px e um fundo mais escuro; o resultado a SemiBold, verde se correria",
            Regex.Matches(xp, "<Border Style=\"\\{StaticResource AutoTestFrame\\}\"><TextBlock x:Name=\"AutoTest_").Count == 8
            && xp.Contains("<Border Style=\"{StaticResource AutoTestFrame}\" Visibility=\"{Binding TestShown, Converter={StaticResource Vis}}\">")
            && Regex.IsMatch(xp, "x:Key=\"AutoTestFrame\"[\\s\\S]{0,300}Surface2[\\s\\S]{0,300}CornerRadius\" Value=\"8\"")
            && ed.Contains("if (i == 0) { run.FontWeight = FontWeights.SemiBold; run.Foreground = would switch { true => Ui.Good, false => Ui.Muted, _ => Ui.Info }; }"), "");
        check("Testar sem fazer: aberta, o botão diz Hide test e fecha-a",
            pag.Contains("btn.Content = Loc.T(\"Hide test\")") && pag.Contains("frame.Visibility = Visibility.Collapsed;") && ed.Contains("Loc.T(\"Hide test\") : Loc.T(\"Test\")"), "");
        check("Testar sem fazer: o teste das tuas faz-se no clique e guarda-se (redesenhar a página nunca grava outro teste)",
            ed.Contains("_autoTests[key] = AutoTestOf(s);") && !pag.Contains("AutoTestOf(") && ed.Contains("Test = _autoTests.TryGetValue(s.Key, out var test) ? test : null"), "");
        check("Testar sem fazer: o passo Start Idle escolhe os jogos no Idle, e ao voltar os marcados lá passam para o passo",
            ed.Contains("_autoChoosingStep = i; ShowPage(\"Idle\");") && pag.Contains("if (_autoChoosingStep >= 0) TakeStepGames();") && ed.Contains("steps[_autoChoosingStep].Games = games;"), "");
        check("Testar sem fazer: as Quick actions dizem o que fariam com a mesma linha do menu",
            MainWindow.QuickTest(MainWindow.ChangeLine(false, true)) == "Would: new IP only" && MainWindow.QuickTest(MainWindow.ChangeLine(true, true)).StartsWith("Can't run now"), "");
        var src = Src("Views", "MainWindow.Automation.cs");
        check("Testar sem fazer: as linhas das Quick actions vêm de NextLine, RejoinLineNow e ChangeLine (não duplicadas)",
            src.Contains("RejoinLineNow()") && src.Contains("ChangeLine(_s.NoPhone, ChangeIpReady)") && src.Contains("_nextLine ??"), "");
        check("Testar sem fazer: há Test em todas as linhas da página (3 Quick actions, 5 da app, e cada uma das tuas pelo modelo)",
            new[] { "qanext", "qarejoin", "qachange" }.Concat(MainWindow.Builtins).All(id => Src("MainWindow.xaml").Contains($"Tag=\"{id}\" Content=\"Test\""))
            && Src("MainWindow.xaml").Contains("Content=\"{Binding TestLabel}\" Foreground=\"{StaticResource Text}\" Click=\"AutoRowTest_Click\""), "");
    }

    static async Task Partida(Action<string, bool, string> check)
    {
        var r = new Relogio();
        var w = new Mundo { Partida = true };
        var e = new AutoEngine(w, r.Now);
        var s = Laggy();
        for (var i = 0; i < 3; i++) await e.Raise(new AutoEvent(AutoTrigger.LinkSample, r.Agora.AddSeconds(30 * i)) { PingMs = 200 }, [s]);
        check("Partida: o aviso sai já e o preset espera pelo fim da partida", w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify }) && e.Waiting == 1
            && e.Trace.Runs[0].End == RunEnd.Waiting, e.Trace.Runs[0].Plain);
        w.Partida = false;
        r.Agora = r.Agora.AddMinutes(20);
        await e.Raise(new AutoEvent(AutoTrigger.MatchEnded, r.Agora), [s]);
        check("Partida: a partida acabou e o preset entra", w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify, AutoCatalog.Preset }) && e.Waiting == 0
            && e.Trace.Runs[0].When.Contains("match ended"), e.Trace.Runs[0].Plain);

        w = new Mundo { Partida = true }; e = new AutoEngine(w, r.Now);
        for (var i = 0; i < 3; i++) await e.Raise(new AutoEvent(AutoTrigger.LinkSample, r.Agora.AddSeconds(30 * i)) { PingMs = 200 }, [s]);
        r.Agora = r.Agora.AddHours(3);
        w.Partida = false;
        await e.Raise(new AutoEvent(AutoTrigger.MatchEnded, r.Agora), [s]);
        check("Partida: passadas 2 h o preset que esperava já não entra", w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify }), string.Join(",", w.Feitos));

        w = new Mundo { Partida = true }; e = new AutoEngine(w, r.Now);
        await e.Raise(Banido(r.Agora), [Ban()]);
        check("Partida: depois de um ban (já saíste) a troca de IP não espera pela partida", w.Feitos.SequenceEqual(new[] { AutoCatalog.ChangeIpRejoin }), "");

        // GSI: qualquer programa do PC lê o token e manda uma partida falsa. Um "partida acabou" só do GSI não solta o preset
        // (firewall): espera pela consola do CS2 ou pelo processo do CS2 a fechar
        w = new Mundo { Partida = true }; r = new Relogio(); e = new AutoEngine(w, r.Now);
        s = Laggy();
        for (var i = 0; i < 3; i++) await e.Raise(new AutoEvent(AutoTrigger.LinkSample, r.Agora.AddSeconds(30 * i)) { PingMs = 200 }, [s]);
        w.Partida = false;
        await e.Raise(new AutoEvent(AutoTrigger.MatchEnded, r.Agora.AddMinutes(5)) { Unverified = true }, [s]);
        check("GSI: um fim de partida só do GSI (falsificável) não aplica o preset; continua à espera", w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify }) && e.Waiting == 1, string.Join(",", w.Feitos));
        w.Consola = true;
        await e.Raise(new AutoEvent(AutoTrigger.MatchEnded, r.Agora.AddMinutes(6)) { Unverified = true }, [s]);
        check("GSI: com a consola do CS2 a confirmar, o preset entra (com o teu sim no ecrã)", w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify, AutoCatalog.Preset }) && e.Waiting == 0
            && w.Perguntas == 1, string.Join(",", w.Feitos) + " " + w.Perguntas);
        // Ataque: a consola sem servidor (ainda não lida, ou a seguir mal) e um fim de partida falso pelo GSI soltavam o preset a meio da partida
        w = new Mundo { Partida = true, Consola = true, Sim = false }; e = new AutoEngine(w, r.Now);
        for (var i = 0; i < 3; i++) await e.Raise(new AutoEvent(AutoTrigger.LinkSample, r.Agora.AddSeconds(30 * i)) { PingMs = 200 }, [s]);
        w.Partida = false;
        await e.Raise(new AutoEvent(AutoTrigger.MatchEnded, r.Agora.AddMinutes(5)) { Unverified = true }, [s]);
        check("GSI: um fim só do GSI pede o sim no ecrã antes de soltar o preset; com não, nada", w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify }) && w.Perguntas == 1, string.Join(",", w.Feitos));

        // Ataque: um kick escrito no console.log por outro programa fazia a app cortar a ligação e mudar de conta sem perguntar
        w = new Mundo { Sim = false }; r = new Relogio(); e = new AutoEngine(w, r.Now);
        await e.Raise(Banido(r.Agora) with { NeedsYes = true }, [Ban()]);
        check("console.log: um ban lido do ficheiro pede o sim no ecrã; com não, não muda o IP", w.Feitos.Count == 0 && w.Perguntas == 1, string.Join(",", w.Feitos));
        w = new Mundo { Janela = false }; e = new AutoEngine(w, r.Now);
        await e.Raise(Banido(r.Agora) with { NeedsYes = true }, [Ban()]);
        check("console.log: com a app escondida não corre (precisa do sim no ecrã)", w.Feitos.Count == 0 && w.Perguntas == 0, string.Join(",", w.Feitos));
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        await e.Raise(Banido(r.Agora) with { NeedsYes = true }, [Ban()]);
        check("console.log: com o sim no ecrã, muda o IP uma vez (uma pergunta só)", w.Feitos.SequenceEqual(new[] { AutoCatalog.ChangeIpRejoin }) && w.Perguntas == 1, string.Join(",", w.Feitos));
        check("console.log: o kick que a app lê do ficheiro vai marcado", Src("Views", "MainWindow.Kick.cs").Contains("{ Kick = kind, Server = server, NeedsYes = true, Afk = ")
            && Src("Views", "MainWindow.Kick.cs").Contains("{ Kick = KickKind.Full, Server = server, NeedsYes = true }"), "");

        // O Change IP & rejoin da automação dizia sempre que correu bem: as falhas nunca contavam e as 3 seguidas nunca a paravam
        var auto = Src("Views", "MainWindow.Automation.cs");
        var activity = Src("Views", "MainWindow.Activity.cs");
        check("Change IP & rejoin: o resultado chega à automação (as falhas contam)",
            auto.Contains("return await w.ChangeIpAndRejoin(\"Automation\") ? new(true,") && auto.Contains("Change IP & rejoin didn't get there (the Log says why)")
            && activity.Contains("async Task<bool> RunCommand(") && activity.Contains("if (!BeginCommand(name, firstStep)) return false;")
            && Src("Views", "MainWindow.Kick.cs").Contains("Task<bool> ChangeIpAndRejoin(string from)"), "");
        w = new Mundo { Falha = true }; r = new Relogio(); e = new AutoEngine(w, r.Now);
        var sb3 = Ban();
        for (var i = 0; i < AutoEngine.BreakAfter; i++) { await e.Raise(Banido(r.Agora), [sb3]); r.Agora = r.Agora.AddMinutes(30); }
        check("Change IP & rejoin: 3 falhas seguidas param a automação", sb3.Paused, string.Join(" | ", e.Trace.Runs.Select(x => x.Result)));

        // Testar sem fazer entrava no histórico e empurrava para fora as corridas a sério (20 por automação)
        var tr = new AutoTrace();
        var t0 = new DateTime(2026, 12, 6, 0, 0, 0);
        for (var i = 0; i < AutoTrace.PerAutomation; i++) tr.Add(new AutoRun { Id = "ban", Name = "Ban", At = t0.AddMinutes(i) });
        for (var i = 0; i < 5; i++) tr.Add(new AutoRun { Id = "ban", Name = "Ban", Test = true, At = t0.AddMinutes(30 + i) });
        check("Histórico: testar sem fazer fica numa linha só e não tira corridas a sério", tr.Runs.Count(x => !x.Test) == AutoTrace.PerAutomation
            && tr.Runs.Count(x => x.Test) == 1, $"{tr.Runs.Count(x => !x.Test)} {tr.Runs.Count(x => x.Test)}");
        w = new Mundo { Partida = true }; e = new AutoEngine(w, r.Now);
        for (var i = 0; i < 3; i++) await e.Raise(new AutoEvent(AutoTrigger.LinkSample, r.Agora.AddSeconds(30 * i)) { PingMs = 200 }, [s]);
        w.Partida = false;
        await e.Raise(new AutoEvent(AutoTrigger.Cs2Closed, r.Agora.AddMinutes(5)) { Exit = Cs2Exit.Normal }, [s]);
        check("GSI: o CS2 a fechar (o processo, visto pela app) solta o preset sem o GSI", w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify, AutoCatalog.Preset }), string.Join(",", w.Feitos));
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        var falso = await e.Raise(Banido(r.Agora) with { Unverified = true }, [Ban()]);
        check("GSI: um evento não confirmado nunca muda o IP nem a conta sozinho", w.Feitos.Count == 0
            && falso[0].Lines.Any(l => l.Ok == false && l.Text.Contains("match info")), falso.FirstOrDefault()?.Plain);
        w.Consola = true;
        await e.Raise(Banido(r.Agora.AddMinutes(1)) with { Unverified = true }, [Ban()]);
        check("GSI: confirmado pela consola, corre (o falso de 1 min antes não gastou o intervalo nem o orçamento de IP)", w.Feitos.SequenceEqual(new[] { AutoCatalog.ChangeIpRejoin }), string.Join(",", w.Feitos));
        check("GSI: só a mudança de IP, conta ou firewall pede confirmação (o aviso e o Idle não)", AutoCatalog.TouchesNetwork(AutoCatalog.Preset) && AutoCatalog.TouchesNetwork(AutoCatalog.ChangeIpRejoin)
            && !AutoCatalog.TouchesNetwork(AutoCatalog.Notify) && !AutoCatalog.TouchesNetwork(AutoCatalog.Idle), "");
        check("GSI: a confirmação vem do processo e da consola do CS2; com o CS2 aberto e a consola sem servidor nada diz que sim nem que não",
            MainWindow.MatchConfirmed(AutoTrigger.MatchEnded, false, true) == true && MainWindow.MatchConfirmed(AutoTrigger.MatchEnded, true, false) == null
            && MainWindow.MatchConfirmed(AutoTrigger.MatchEnded, true, true) == false && MainWindow.MatchConfirmed(AutoTrigger.MatchStarted, true, true) == true
            && MainWindow.MatchConfirmed(AutoTrigger.MatchStarted, true, false) == false && MainWindow.MatchConfirmed(AutoTrigger.Kicked, true, true) == false, "");
        check("GSI: os eventos da partida chegam marcados como não confirmados", Src("Views", "MainWindow.GameState.cs").Contains("AutoTrigger.MatchEnded, DateTime.Now) { Unverified = true }"), "");
        // Desligar o GSI enquanto a escrita do .cfg corria: a remoção podia ir primeiro e o ficheiro ficava no CS2
        var gsi = Src("Views", "MainWindow.GameState.cs");
        var parar = gsi[gsi.IndexOf("void StopGameState(bool removeCfg)", StringComparison.Ordinal)..];
        check("GSI: desligado a meio da escrita, o .cfg acabado de escrever também sai",
            gsi.Contains("_gsiCfgTakenAway = false;") && parar.IndexOf("if (!removeCfg) return;", StringComparison.Ordinal) < parar.IndexOf("_gsiCfgTakenAway = true;", StringComparison.Ordinal)
            && gsi.Contains("_ = Task.Run(() => Cs2GameState.RemoveCfg(written, out _));"), "");

        // Teste real: "When a match ends: Change IP" nunca corria ao sair da partida para o menu. O GSI diz o fim às 13:54:32 e a
        // consola (lida a cada 5 s) só diz o disconnect às 13:54:36: a confirmação lida no mesmo instante dava "não" e parava logo
        static AutoSetup Ip(string id, AutoTrigger t, params string[] passos) => new() { Id = id, On = true, Agreed = true, Trigger = t, Steps = passos.Select(a => new AutoStepSetup { Action = a }).ToList() };
        List<AutoRun> runs;
        var fimJa = new AutoEvent(AutoTrigger.MatchEnded, r.Agora) { Unverified = true };
        check("Fim de partida: a consola atrasada tem até 15 s para apanhar o fim; um sim, um nada ou outro evento contam logo",
            AutoEngine.ConsoleCatchUp == TimeSpan.FromSeconds(15)
            && AutoEngine.ConsoleMayCatchUp(AutoTrigger.MatchEnded, false, TimeSpan.Zero) && AutoEngine.ConsoleMayCatchUp(AutoTrigger.MatchEnded, false, TimeSpan.FromSeconds(14))
            && !AutoEngine.ConsoleMayCatchUp(AutoTrigger.MatchEnded, false, TimeSpan.FromSeconds(15)) && !AutoEngine.ConsoleMayCatchUp(AutoTrigger.MatchEnded, null, TimeSpan.Zero)
            && !AutoEngine.ConsoleMayCatchUp(AutoTrigger.MatchEnded, true, TimeSpan.Zero) && !AutoEngine.ConsoleMayCatchUp(AutoTrigger.MatchStarted, false, TimeSpan.Zero)
            && !AutoEngine.ConsoleMayCatchUp(AutoTrigger.Kicked, false, TimeSpan.Zero), "");
        var pausas = 0;
        w = new Mundo { Consola = false }; e = new AutoEngine(w, r.Now);
        w.AoPausar = () => { if (++pausas == 4) w.ConsolaCala = true; };   // 4 s depois a consola vai para o menu: nem sim nem não
        runs = await e.Raise(fimJa, [Ip("m1", AutoTrigger.MatchEnded, AutoCatalog.ChangeIp)]);
        check("Fim de partida: a consola chega ao menu 4 s depois e a mudança de IP corre (com o sim no ecrã, como antes)",
            w.Feitos.SequenceEqual(new[] { AutoCatalog.ChangeIp }) && w.Perguntas == 1 && pausas == 4 && runs.Single().End == RunEnd.Done, runs.FirstOrDefault()?.Plain);
        pausas = 0;
        w = new Mundo { Consola = false }; e = new AutoEngine(w, r.Now);
        w.AoPausar = () => { if (++pausas == 3) w.Consola = true; };   // o CS2 fechou entretanto: provado, sem pergunta
        runs = await e.Raise(fimJa, [Ip("m2", AutoTrigger.MatchEnded, AutoCatalog.ChangeIp)]);
        check("Fim de partida: o CS2 fecha durante a espera e corre sem perguntar", w.Feitos.SequenceEqual(new[] { AutoCatalog.ChangeIp }) && w.Perguntas == 0 && pausas == 3, runs.FirstOrDefault()?.Plain);
        pausas = 0;
        w = new Mundo { Consola = false }; e = new AutoEngine(w, r.Now);
        w.AoPausar = () => pausas++;
        runs = await e.Raise(fimJa, [Ip("m3", AutoTrigger.MatchEnded, AutoCatalog.ChangeIp)]);
        check("Fim de partida: a consola que continua no servidor depois dos 15 s desmente-o e nada corre (sem buraco)",
            w.Feitos.Count == 0 && w.Perguntas == 0 && pausas == 15 && runs.Single().Result.Contains("console didn't confirm"), runs.FirstOrDefault()?.Plain);
        pausas = 0;
        w = new Mundo { Consola = false }; e = new AutoEngine(w, r.Now);
        w.AoPausar = () => pausas++;
        runs = await e.Raise(fimJa, [new AutoSetup { Id = "m4", On = true, Trigger = AutoTrigger.MatchEnded, Steps = [new() { Action = AutoCatalog.Notify }] }]);
        check("Fim de partida: um aviso (nem rede nem conta) corre logo, sem esperar pela consola", w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify }) && pausas == 0, runs.FirstOrDefault()?.Plain);
        // O preset que esperava pelo fim da partida: o mesmo atraso da consola deixava-o à espera até ao fim seguinte
        pausas = 0;
        w = new Mundo { Partida = true, Consola = false }; r = new Relogio(); e = new AutoEngine(w, r.Now);
        var lag = Laggy();
        for (var i = 0; i < 3; i++) await e.Raise(new AutoEvent(AutoTrigger.LinkSample, r.Agora.AddSeconds(30 * i)) { PingMs = 200 }, [lag]);
        w.Partida = false;
        w.AoPausar = () => { if (++pausas == 4) w.ConsolaCala = true; };
        await e.Raise(new AutoEvent(AutoTrigger.MatchEnded, r.Agora.AddMinutes(5)) { Unverified = true }, [lag]);
        check("Fim de partida: o preset que esperava entra quando a consola chega ao menu (com o sim no ecrã)",
            w.Feitos.SequenceEqual(new[] { AutoCatalog.Notify, AutoCatalog.Preset }) && e.Waiting == 0 && w.Perguntas == 1, string.Join(",", w.Feitos));

        // "Turn on …?" de uma automação que só muda o IP falava de outra conta e da troca de conta
        var soIp = AutoCatalog.Of(Ip("t1", AutoTrigger.MatchEnded, AutoCatalog.ChangeIp));
        var soIpTexto = MainWindow.AutoWhatItDoes(soIp, new AutoSetup()) + MainWindow.AutoWhatItDoes(soIp, new AutoSetup { AskEachTime = true });
        var conta = MainWindow.AutoWhatItDoes(AutoCatalog.Of(Ip("t2", AutoTrigger.MatchEnded, AutoCatalog.NextAccount)), new AutoSetup());
        check("Ligar: só Change IP não fala de outra conta; Next account e Change IP & rejoin falam",
            !soIpTexto.Contains("account") && soIpTexto.Contains("Can't be undone: the new IP.") && soIpTexto.Contains("without asking you each time")
            && soIpTexto.Contains("It asks you on screen each time before it changes your IP.")
            && conta.Contains("log in to another account") && conta.Contains("the account switch")
            && MainWindow.AutoWhatItDoes(AutoCatalog.Find("ban"), new AutoSetup()).Contains("the account switch")
            && !MainWindow.AutoSwitchesAccount(soIp) && MainWindow.AutoSwitchesAccount(AutoCatalog.Find("ban")), soIpTexto);
        var novas = new[]
        {
            "It asks you on screen each time before it changes your IP. It never does it in the middle of a match, never turns protection off, and runs at most {0} times an hour, {1} apart.",
            "It can change your IP without asking you each time. It never does it in the middle of a match, never turns protection off, and runs at most {0} times an hour, {1} apart.",
            "Can't be undone: the new IP.",
        };
        var faltam = new[] { "de", "es", "pl", "pt-BR", "ru", "tr" }.Where(l =>
        {
            var d = JsonSerializer.Deserialize<Dictionary<string, string>>(Src("Lang", l + ".json"));
            return novas.Any(k => !d.TryGetValue(k, out var v) || string.IsNullOrWhiteSpace(v) || v == k || k.Contains("{1}") && !v.Contains("{1}"));
        }).ToList();
        check("Ligar: os textos novos estão nas 6 línguas", faltam.Count == 0, string.Join(",", faltam));
    }

    static void Registo(Action<string, bool, string> check)
    {
        var t = new AutoTrace();
        var at = new DateTime(2026, 12, 5, 10, 0, 0);
        for (var i = 0; i < 25; i++) t.Add(new AutoRun { Id = "ban", Name = "x", At = at.AddMinutes(i), Result = "r" });
        check("Registo: guarda as últimas 20 de cada automação, a mais nova primeiro", t.Runs.Count == 20 && t.Runs[0].At == at.AddMinutes(24), $"{t.Runs.Count}");
        for (var i = 0; i < 400; i++) t.Add(new AutoRun { Id = "a" + i, Name = "x", At = at.AddMinutes(30 + i), Result = "r" });
        check("Registo: no máximo 300 no total", t.Runs.Count == AutoTrace.Total, $"{t.Runs.Count}");
        t.Add(new AutoRun { Id = "late", Name = "x", At = at.AddDays(20), Result = "r" });
        check("Registo: nada com mais de 14 dias", t.Runs.All(r => r.At >= at.AddDays(20) - AutoTrace.Keep), "");
        t.Add(new AutoRun { Id = "late", Name = "x", At = at.AddDays(20).AddMinutes(1), Test = true, Result = "r" });
        check("Registo: a última corrida não conta os testes", t.Last("late").Test == false, "");
        var b = t.Builtin("weak", "Weak connection: switch to Game only", at.AddDays(20), "The phone's connection turned weak: 180 ms", "Switched Whole PC to Game only until it's fine again");
        check("Registo: as da app escrevem o que as fez correr e o que fizeram", b.Builtin && b.Lines.Count == 2 && b.End == RunEnd.Done && t.Last("weak") == b && b.Plain.Contains("180 ms"), b.Plain);
        check("Registo: a última vez numa frase (hoje, ontem, a data)", MainWindow.AutoLastText(b, at.AddDays(20)) == "Last time: today 10:00, done" && MainWindow.AutoLastText(null, at) == "Never ran"
            && MainWindow.AutoWhen(at.AddDays(19), at.AddDays(20)) == "yesterday 10:00", MainWindow.AutoLastText(b, at.AddDays(20)));
        var preso = new AutoRun { Id = "ban", Name = "x", At = at.AddDays(20), End = RunEnd.NotRun, Result = "Skipped: it ran 1 min ago and waits at least 2 min between runs." };
        check("Registo: a que não correu diz porquê sem o \"Skipped:\" do registo", MainWindow.AutoLastText(preso, at.AddDays(20)) == "Last time: today 10:00, didn't run: it ran 1 min ago and waits at least 2 min between runs", MainWindow.AutoLastText(preso, at.AddDays(20)));
        check("Registo: o resumo da página", MainWindow.AutoSummary(0, 0) == "None of yours is on · nothing ran today" && MainWindow.AutoSummary(2, 3) == "2 of yours are on · 3 ran today"
            && MainWindow.AutoSummary(1, 1) == "1 of yours is on · 1 ran today", MainWindow.AutoSummary(2, 3));
        var feita = new AutoRun { Id = "ban", Name = "If I'm banned: new IP and rejoin", At = at.AddDays(20), When = "Banned from 192.0.2.44:27015", End = RunEnd.Done, Result = "Completed." };
        feita.Lines.Add(new(true, "The server is in your list"));
        feita.Lines.Add(new(true, "Ran Change IP & rejoin (the Log has each step)"));
        var linha = new AutoRunRow(feita, at.AddDays(20));
        check("Registo: What happened conta cada vez em frases, sem símbolos", linha.Head == "today 10:00 · If I'm banned: new IP and rejoin · done"
            && linha.Why == "Banned from 192.0.2.44:27015. The server is in your list. Ran Change IP & rejoin (the Log has each step)." && !linha.Why.Contains('✓'), linha.Why);
        check("Registo: e a que não correu diz porquê na frase", AutoRunRow.Prose(preso).EndsWith("It ran 1 min ago and waits at least 2 min between runs."), AutoRunRow.Prose(preso));
    }

    static void Definicoes(Action<string, bool, string> check)
    {
        check("Quem atualiza: um settings.json novo não tem nenhuma automação (nada ligado)", new Settings().Automations.Count == 0, "");
        var velho = JsonSerializer.Deserialize<Settings>("{\"SwitchIp\":true,\"AutoModeByQuality\":true}");
        check("Quem atualiza: um settings.json de antes lê-se sem automações e com o resto igual", velho.Automations.Count == 0 && velho.SwitchIp && velho.AutoModeByQuality, "");
        var s = new Settings();
        s.Automations.Add(new AutoSetup { Template = "laggy", On = true, PingMs = 100, Preset = Guid.Parse("11111111-2222-3333-4444-555555555555") });
        s.Automations.Add(new AutoSetup { Template = "from-the-future", On = true });
        var back = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s));
        check("Definições: as automações vão e voltam do settings.json; um modelo desconhecido fica guardado", back.Automations.Count == 2 && back.Automations[0].PingMs == 100
            && back.Automations[0].Preset == s.Automations[0].Preset && back.Automations[1].Template == "from-the-future", "");
        var e = new AutoEngine(new Mundo(), () => DateTime.Now);
        check("Definições: um modelo desconhecido não corre nem parte o motor", e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, DateTime.Now), back.Automations).GetAwaiter().GetResult().Count == 0, "");
        var c = new AutoSetup { PingMs = 5, ForSeconds = 1, WaitMinutes = 900, Games = [0, 440, 440] }.Clamp();
        check("Definições: campos escritos à mão ficam nos limites", c.PingMs == 40 && c.ForSeconds == 60 && c.WaitMinutes == 30 && c.Games.SequenceEqual(new uint[] { 440 }), "");
        check("Definições: os campos de antes não mudaram de nome nem de valor de origem", new Settings() is { AutoModeByQuality: true, SwitchIp: true, SwitchAccount: true, SwitchRejoin: true, SwitchOpenWith: true }
            && Telemetry.SettingNames.Contains("AutoModeByQuality") && !Telemetry.SettingNames.Contains("Automations"), "");
    }

    /// <summary>As que a app já tinha: o mesmo código de antes, com uma linha no registo e nada mais.</summary>
    static void Escondidas(Action<string, bool, string> check)
    {
        var q = Src("Views", "MainWindow.Quality.cs");
        check("Escondidas: rede fraca continua a baixar o Whole PC com a mesma regra e o mesmo campo",
            q.Contains("if (_s.AutoModeByQuality && WholePcOn && TryDropWholePc(q)) return;") && q.Contains("_s.WholePcBeforeWeak = _s.Mode == \"all\" ? \"all\" : \"game\";")
            && q.Contains("if (Steam.Cs2Running) { Toast(Loc.T(\"Mobile connection is fine again. Whole PC comes back when you close CS2.\"), true); return; }"), "");
        check("Escondidas: as linhas do registo da rede fraca vêm depois do que fazia (não mudam o retorno)",
            q.IndexOf("AutoBuiltin(\"weak\", Loc.F(\"The phone's connection turned weak: {0}\", q.Text), Loc.T(\"Switched", StringComparison.Ordinal) > q.IndexOf("_s.GameMode = false;", StringComparison.Ordinal), "");
        var rp = Src("Views", "MainWindow.RegionPresets.cs");
        check("Escondidas: o preset ao abrir o CS2 tenta o mesmo e devolve o mesmo",
            rp.Contains("var applied = await ApplyRegionPreset(state, preset, onStart: true);") && rp.Contains("return applied != null;"), "");
        var ow = Src("Views", "MainWindow.OpenWith.cs");
        check("Escondidas: Open with CS2 abre os mesmos programas pelo ShellLaunch (nunca com o admin da app)",
            ow.Contains("if (ShellLaunch.IsRunning(p.Path)) continue;") && ow.Contains("var err = ShellLaunch.Open(p.Path, p.AsAdmin);"), "");
        var cf = Src("Views", "MainWindow.Configs.cs");
        check("Escondidas: a cópia de configs corre igual; o registo só as que a app faz sozinha",
            cf.Contains("ReportCfg(results, why, manual, jobs);") && cf.Contains("if (!manual && !CfgTrigger.Asked(why))"), "");
        var k = Src("Views", "MainWindow.Kick.cs");
        check("Escondidas: a pergunta depois do kick e do ban é a mesma; só se cala quando a tua automação fica com o ban",
            k.Contains("if (!taken && inList != null && Dialog.Visibility != Visibility.Visible && !_changingIp && !_rejoining && _command == null) _ = OfferRejoin(d);")
            && k.Contains("var yes = await Ask(title, text, Loc.T(\"Next account\"), Loc.T(\"Not now\"), offer: true);") && k.Contains("if (yes) await RejoinAfterBan("), "");
        var a = Src("Views", "MainWindow.Automation.cs");
        check("Escondidas: no demo nada corre nem fica registado", a.Contains("if (_demo || _restored || !AutoSetups.Any(s => s is { On: true })) return;")
            && a.Contains("void AutoBuiltin(string id, string when, string did, bool ok = true)\n    {\n        if (_demo) return;"), "");
        check("Escondidas: cada uma diz o que faz agora", MainWindow.BuiltinStartPreset(null).StartsWith("No preset") && MainWindow.BuiltinStartPreset("Europe").Contains("Europe")
            && MainWindow.BuiltinOpenWith([]).StartsWith("No programs") && MainWindow.BuiltinOpenWith(["Discord"]).Contains("Discord")
            && MainWindow.BuiltinWeak(false, true, false).StartsWith("Whole PC stays on") && MainWindow.BuiltinWeak(true, false, false).Contains("nothing to switch") && MainWindow.BuiltinWeak(true, true, true).StartsWith("Game only now")
            && MainWindow.BuiltinConfigs(false, false, true, true).Contains("Modules") && MainWindow.BuiltinConfigs(true, true, true, true).Contains("nothing by itself")
            && MainWindow.BuiltinAsk(true).Contains("\"If I'm banned\" automation") && !MainWindow.BuiltinAsk(false).Contains("If I'm banned"), "");
        check("Escondidas: ao lado do nome, ligada ou desligada como o campo de onde vem; a pergunta sempre ligada",
            MainWindow.BuiltinOn("startpreset", null, 0, false, false) == false && MainWindow.BuiltinOn("startpreset", "EU", 0, false, false)
            && !MainWindow.BuiltinOn("openwith", null, 0, true, true) && MainWindow.BuiltinOn("openwith", null, 2, false, false)
            && MainWindow.BuiltinOn("weak", null, 0, true, false) && !MainWindow.BuiltinOn("configs", null, 0, true, false) && MainWindow.BuiltinOn("askafter", null, 0, false, false)
            && MainWindow.AutoStateChip(true, false, true).Text == "Always on" && MainWindow.AutoStateChip(true, true, false).Text == "Stopped"
            && MainWindow.AutoStateChip(true, false, false).Text == "On" && MainWindow.AutoStateChip(false, false, false).Text == "Off", "");
        check("Escondidas: o interruptor da rede fraca é o mesmo campo de Connection > Mobile data", a.Contains("_s.AutoModeByQuality = AutoOn_Weak.IsChecked == true;"), "");
    }

    static void Pagina(Action<string, bool, string> check)
    {
        var p = PageRegistry.Find("Automations");
        check("Página: Automations no grupo Automation, sempre à vista (sem parte)", p != null && p.Group == NavGroup.Automation && MainWindow.PartOfPage("Automations") == null
            && p.AutomationId == "NavAutomations", "");
        var x = Src("MainWindow.xaml");
        check("Página: as linhas da app com o seu nome (último resultado e teste); as tuas de uma lista com o editor entre as de cima e as de baixo",
            new[] { "StartPreset", "OpenWith", "Weak", "Configs", "AskAfter" }.All(t => x.Contains($"x:Name=\"AutoLast_{t}\"") && x.Contains($"x:Name=\"AutoTest_{t}\"") && x.Contains($"x:Name=\"AutoLine_{t}\""))
            && Regex.IsMatch(x, "x:Name=\"AutoMineAbove\"[\\s\\S]*x:Name=\"AutoEditor\"[\\s\\S]*x:Name=\"AutoMineBelow\"") && x.Contains("x:Key=\"AutoMineRowTpl\""), "");
        check("Página: as tuas por ordem, as três prontas primeiro (como guardadas ou como vêm) e depois as feitas por ti",
            MainWindow.MineInOrder([new AutoSetup { Id = "a1", Trigger = AutoTrigger.Cs2Opened }, new AutoSetup { Template = "laggy", PingMs = 150 }]) is var m
            && m.Select(s => s.Key).SequenceEqual(new[] { "ban", "laggy", "idle", "a1" }) && m[1].PingMs == 150, "");
        var lag = Laggy();
        var esp = MainWindow.Spelled(lag);
        check("Página: Edit mostra a pronta com todas as peças por escrito e corre igual depois de guardada",
            esp.Trigger == AutoTrigger.LinkSample && esp.Conditions.SequenceEqual(new[] { AutoCatalog.Cs2Open }) && esp.Steps.Select(s => s.Action).SequenceEqual(new[] { AutoCatalog.Notify, AutoCatalog.Preset })
            && esp.Steps[1].Preset == lag.Preset && esp.Steps[1].AfterMatch && esp.PerHour == 3 && AutoCatalog.Of(esp).Level == AutoLevel.Undoable, "");
        var espIdle = MainWindow.Spelled(Idle());
        check("Página: no Idle, os jogos e a espera passam para os passos; a condição dos jogos fica no próprio passo",
            espIdle.Closes == CloseKind.Normal && espIdle.Steps[0].Minutes == 2 && espIdle.Steps[1].Games.SequenceEqual(new uint[] { 440, 570 }) && !espIdle.Conditions.Contains(AutoCatalog.IdleReady)
            && AutoCatalog.Of(espIdle).Steps[1].Recheck == AutoCatalog.Cs2Closed, "");
        check("Página: mais ideias para começar, nenhuma muda o IP", AutoCatalog.Ideas.Length >= 2 && AutoCatalog.Ideas.All(i => AutoCatalog.Of(i) is { } t && !t.ChangesIp && t.Level < AutoLevel.CutsConnection), "");
        var edSrc = Src("Views", "MainWindow.AutomationEdit.cs");
        check("Página: guardar uma que passa a cortar a ligação volta a pedir o sim; Delete e Back to how it came perguntam antes",
            edSrc.Contains("d.Agreed = t.Level >= AutoLevel.MovesServer && sameCuts;") && edSrc.Contains("offNote = !await TurnOnAuto(d, t);")
            && edSrc.Contains("if (!await Ask(Loc.F(\"Delete {0}?\"") && edSrc.Contains("if (!await Ask(Loc.F(\"Put {0} back as it came?\""), "");
        check("Página: os nomes das linhas batem com AutoTag", MainWindow.AutoTag("startpreset") == "StartPreset" && MainWindow.AutoTag("askafter") == "AskAfter" && MainWindow.AutoTag("qanext") == "QaNext", "");
        check("Página: a mesma pergunta antes de ligar diz o que não volta atrás", MainWindow.AutoWhatItDoes(AutoCatalog.Find("ban"), new AutoSetup()).Contains("Can't be undone")
            && MainWindow.AutoWhatItDoes(AutoCatalog.Find("ban"), new AutoSetup()).Contains("never turns protection off"), "");
    }
}
