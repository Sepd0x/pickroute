using System.IO;
using SRT;
using SRT.Core;

// Automações combinadas (src/Core/Automation/AutoEngine.cs): várias ao mesmo tempo, eventos repetidos, atrasados ou fora de ordem,
// meia-noite, hora mudada, suspensão, limites, Testar sem efeitos, ciclos e nada a meio de uma partida. Relógio virtual e um mundo
// falso que conta cada efeito (passo corrido, pergunta no ecrã, espera pela vez).
static class AutomacoesCombinadasTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    sealed class Relogio { public DateTime Agora = new(2026, 12, 5, 20, 0, 0); public DateTime Now() => Agora; }

    /// <summary>A app como o motor a vê. Cada passo corrido fica em Feitos ("ação:quem"); cada pergunta e cada pausa contam.</summary>
    sealed class Mundo : IAutoWorld
    {
        public bool Cs2 = true, InList = true, Partida, Janela = true, Sim = true;
        public bool? Consola = true;
        public string Ocupado;
        public DateTime? Entrou;
        public readonly List<string> Feitos = new();
        public int Perguntas, Pausas;
        /// <summary>Corre dentro do passo (uma espera que só acaba quando o teste quer, um evento que o passo provoca).</summary>
        public Func<AutoStep, AutoSetup, Task> AoCorrer;
        public Func<Task> AoPerguntar;

        public bool InMatch => Partida;
        public bool WindowShown => Janela;
        public string Busy => Ocupado;
        public Task Pause(TimeSpan t) { Pausas++; Ocupado = null; return Task.CompletedTask; }
        public async Task<bool> AskOnScreen(string title, string text) { Perguntas++; if (AoPerguntar != null) await AoPerguntar(); return Sim; }
        public bool? Confirms(AutoEvent e) => Consola;
        public bool JoinedSince(DateTime at) => Entrou > at;

        public (bool Ok, string Text) Check(string c, AutoSetup s, AutoEvent e) => c switch
        {
            AutoCatalog.Cs2Open => (Cs2, Cs2 ? "CS2 is open" : "CS2 isn't open"),
            AutoCatalog.Cs2Closed => (!Cs2, Cs2 ? "CS2 is open again" : "CS2 is still closed"),
            AutoCatalog.ServerInList => (InList, InList ? "The server is in your list" : "The server isn't in your list"),
            AutoCatalog.IdleReady => (s.Games.Count > 0, "games"),
            _ => (false, c),
        };

        public AutoPlan Plan(AutoStep step, AutoSetup s, AutoEvent e) =>
            step.Action == AutoCatalog.Preset ? new((step.Preset ?? s.Preset) != null, "preset") : new(true, step.Action);

        public async Task<AutoDone> Run(AutoStep step, AutoSetup s, AutoEvent e)
        {
            Feitos.Add(step.Action + ":" + s.Key);
            if (AoCorrer != null) await AoCorrer(step, s);
            return new AutoDone(true, step.Action);
        }

        public int Conta(string action) => Feitos.Count(x => x.StartsWith(action + ":", StringComparison.Ordinal));
    }

    static AutoSetup Minha(string id, AutoTrigger t, params string[] passos) => new()
    {
        Id = id, On = true, Agreed = true, Trigger = t,
        Steps = passos.Select(a => new AutoStepSetup { Action = a, Minutes = a == AutoCatalog.Wait ? 2 : null, Preset = a == AutoCatalog.Preset ? Guid.NewGuid() : null }).ToList(),
    };

    static AutoSetup Ban() => new() { Template = "ban", On = true, Agreed = true };
    static AutoSetup Laggy() => new() { Template = "laggy", On = true, Preset = Guid.NewGuid() };
    static AutoSetup Idle() => new() { Template = "idle", On = true, Games = [440] };
    static AutoEvent Banido(DateTime at) => new(AutoTrigger.Kicked, at) { Kick = KickKind.Ban, Server = "192.0.2.44:27015" };
    static AutoEvent Amostra(DateTime at, int ms) => new(AutoTrigger.LinkSample, at) { PingMs = ms };

    public static void Run(Action<string, bool, string> check)
    {
        Contraditorias(check).GetAwaiter().GetResult();
        Repetidos(check).GetAwaiter().GetResult();
        MeiaNoite(check).GetAwaiter().GetResult();
        HoraMudada(check).GetAwaiter().GetResult();
        Suspensao(check).GetAwaiter().GetResult();
        TestarSemEfeitos(check).GetAwaiter().GetResult();
        Ciclos(check).GetAwaiter().GetResult();
        Partida(check).GetAwaiter().GetResult();
        PerguntarCadaVez(check).GetAwaiter().GetResult();
    }

    // "Ask me each time": uma que troca o IP ou a conta pergunta no ecrã em cada corrida e só segue com o clique (desligada por defeito)
    static async Task PerguntarCadaVez(Action<string, bool, string> check)
    {
        var r = new Relogio();
        var antiga = System.Text.Json.JsonSerializer.Deserialize<AutoSetup>("{\"Template\":\"ban\",\"On\":true,\"Agreed\":true}");
        var ida = System.Text.Json.JsonSerializer.Deserialize<AutoSetup>(System.Text.Json.JsonSerializer.Serialize(new AutoSetup { Template = "ban", AskEachTime = true }));
        check("Cada vez: desligada por defeito (nova e num settings.json de antes), e vai e volta do settings.json", !new AutoSetup().AskEachTime && !antiga.AskEachTime && ida.AskEachTime, "");

        // Desligada: como hoje, o sim ao ligar chega
        var w = new Mundo(); var e = new AutoEngine(w, r.Now);
        await e.Raise(Banido(r.Agora), [Ban()]);
        check("Cada vez: desligada, o ban corre sem perguntar (como antes)", w.Conta(AutoCatalog.ChangeIpRejoin) == 1 && w.Perguntas == 0, string.Join(",", w.Feitos));

        // Ligada: pergunta, e com o clique corre
        AutoSetup Pergunta() { var s = Ban(); s.AskEachTime = true; return s; }
        var ban = Pergunta();
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        var runs = await e.Raise(Banido(r.Agora), [ban]);
        check("Cada vez: ligada, pergunta no ecrã e com o sim corre", w.Perguntas == 1 && w.Conta(AutoCatalog.ChangeIpRejoin) == 1 && runs.Single().End == RunEnd.Done, runs.Single().Plain);

        // Sem o clique não corre, fica no histórico, e não gasta o intervalo
        w = new Mundo { Sim = false }; e = new AutoEngine(w, r.Now);
        runs = await e.Raise(Banido(r.Agora), [ban]);
        check("Cada vez: sem o clique não corre e fica em What happened com o porquê", w.Conta(AutoCatalog.ChangeIpRejoin) == 0 && runs.Single().End == RunEnd.NotRun
            && !runs[0].Stopped && runs[0].Result.Contains("you said no") && e.Trace.Last("ban") == runs[0], runs.Single().Plain);
        w.Sim = true;
        runs = await e.Raise(Banido(r.Agora.AddSeconds(20)), [ban]);
        check("Cada vez: um não não gasta o intervalo (o ban a seguir ainda pode correr)", w.Conta(AutoCatalog.ChangeIpRejoin) == 1 && runs.Single().End == RunEnd.Done, runs.Single().Plain);

        // Com a app escondida não corre (não há onde clicar), e diz porquê
        w = new Mundo { Janela = false }; e = new AutoEngine(w, r.Now);
        runs = await e.Raise(Banido(r.Agora), [ban]);
        check("Cada vez: com a app escondida não corre nem pergunta, e o registo diz porquê", w.Feitos.Count == 0 && w.Perguntas == 0 && runs.Single().End == RunEnd.NotRun
            && runs[0].Lines.Any(l => l.Ok == false && l.Text.Contains("asks you each time")), runs.Single().Plain);
        check("Cada vez: com a app escondida não fica com o ban (a pergunta da app volta); à vista fica",
            !e.WouldTake(Banido(r.Agora), [ban]) && new AutoEngine(new Mundo(), r.Now).WouldTake(Banido(r.Agora), [ban]), "");

        // Uma pergunta só por corrida, mesmo num ban lido do console.log (que já pedia o sim)
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        await e.Raise(Banido(r.Agora) with { NeedsYes = true }, [ban]);
        var proxima = Minha("q1", AutoTrigger.Cs2Opened, AutoCatalog.ChangeIp, AutoCatalog.NextAccount);
        proxima.AskEachTime = true;
        await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [proxima]);
        check("Cada vez: uma pergunta por corrida (também com o ban lido do console.log e com dois passos que cortam)", w.Perguntas == 2
            && w.Conta(AutoCatalog.ChangeIpRejoin) == 1 && w.Conta(AutoCatalog.ChangeIp) == 1 && w.Conta(AutoCatalog.NextAccount) == 1, $"{w.Perguntas} {string.Join(",", w.Feitos)}");

        // Os passos que não cortam a ligação não perguntam
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        var aviso = Minha("q2", AutoTrigger.Cs2Opened, AutoCatalog.Notify, AutoCatalog.Preset);
        aviso.AskEachTime = true;
        await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [aviso]);
        check("Cada vez: um aviso ou um preset não perguntam", w.Perguntas == 0 && w.Feitos.Count == 2, string.Join(",", w.Feitos));

        // Testar diz que perguntaria, sem perguntar
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        var teste = e.Test(ban, Banido(r.Agora));
        check("Cada vez: Testar diz que perguntaria primeiro, sem perguntar nem correr", w.Perguntas == 0 && w.Feitos.Count == 0
            && teste.Lines.Any(l => l.Ok == null && l.Text == "Would ask you on screen first (Ask me before every run).") && teste.End == RunEnd.Done, teste.Plain);

        // O que diz antes de ligar, e o editor
        var t = AutoCatalog.Of(ban);
        check("Cada vez: antes de ligar, diz que pergunta cada vez (ou que não pergunta, desligada)",
            MainWindow.AutoWhatItDoes(t, ban).Contains("It asks you on screen each time") && MainWindow.AutoWhatItDoes(t, Ban()).Contains("without asking you each time"), "");
        var xaml = Src("MainWindow.xaml");
        var ed = Src("Views", "MainWindow.AutomationEdit.cs");
        check("Cada vez: no editor, uma caixa Ask me before every run ao lado do aviso de que um passo corta a ligação, só quando corta",
            xaml.Contains("x:Name=\"AutoEdAskEach\"") && xaml.Contains("Content=\"Ask me before every run\"") && ed.Contains("AutoEdAskEach.Visibility = AutoEdAsks.Visibility;")
            && ed.Contains("d.AskEachTime = AutoEdAskEach.IsChecked == true;"), "");
        var faltam = new[] { "de", "es", "pl", "pt-BR", "ru", "tr" }.Where(l => !new[] { "Ask me before every run", "{0}. Do this now: {1}?", "Not done: it asks you each time, and the app was hidden.",
            "Would ask you on screen first (Ask me before every run)." }.All(k => Src("Lang", l + ".json").Contains(System.Text.Json.JsonSerializer.Serialize(k) + ":"))).ToList();
        check("Cada vez: os textos novos estão nas seis línguas", faltam.Count == 0, string.Join(",", faltam));
    }

    // Várias ao mesmo tempo, algumas a dizer o contrário umas das outras
    static async Task Contraditorias(Action<string, bool, string> check)
    {
        var r = new Relogio();

        // Duas que mudam o IP no mesmo ban: depois da primeira voltar a entrar, a segunda não troca de conta a meio da partida
        var w = new Mundo();
        w.AoCorrer = (step, s) =>
        {
            if (step.Action == AutoCatalog.ChangeIpRejoin) { w.Partida = true; w.Entrou = r.Agora.AddSeconds(20); }
            return Task.CompletedTask;
        };
        var e = new AutoEngine(w, r.Now);
        var conta = Minha("c1", AutoTrigger.Kicked, AutoCatalog.NextAccount);
        var runs = await e.Raise(Banido(r.Agora), [Ban(), conta]);
        check("Combinadas: duas que mudam o IP no mesmo ban, a 2.ª não corre depois de a 1.ª voltar a entrar",
            w.Feitos.SequenceEqual(new[] { "change-ip-rejoin:ban" }) && runs.Count == 2 && runs[1].End == RunEnd.NotRun && runs[1].Result.Contains("you're in a match"),
            string.Join(" | ", runs.Select(x => x.Plain)));

        // Uma tua que só avisa depois de um ban não cala a pergunta da app (não faz o que a pergunta oferece)
        e = new AutoEngine(new Mundo(), r.Now);
        var aviso = new AutoSetup { Id = "k1", On = true, Trigger = AutoTrigger.Kicked, AnyKick = true, Steps = [new() { Action = AutoCatalog.Notify }] };
        var espera = new AutoSetup { Id = "k2", On = true, Trigger = AutoTrigger.Kicked, Steps = [new() { Action = AutoCatalog.Wait, Minutes = 1 }, new() { Action = AutoCatalog.Preset, Preset = Guid.NewGuid() }] };
        check("Combinadas: uma que só avisa (ou espera e muda o preset) depois de um ban não fica com a pergunta da app",
            !e.WouldTake(Banido(r.Agora) with { NeedsYes = true }, [aviso]) && !e.WouldTake(Banido(r.Agora), [aviso, espera])
            && !e.WouldTake(Banido(r.Agora) with { Kick = KickKind.Kick }, [aviso]), "");
        check("Combinadas: com uma que troca o IP ou a conta, fica com ela (com ou sem outra que só avisa)",
            e.WouldTake(Banido(r.Agora), [aviso, Ban()]) && e.WouldTake(Banido(r.Agora), [Minha("k3", AutoTrigger.Kicked, AutoCatalog.Notify, AutoCatalog.NextAccount)]), "");

        // A que espera (o Idle, 2 min) não atrasa as outras do mesmo evento: correm logo, pela ordem da lista
        w = new Mundo { Cs2 = false };
        var solta = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        w.AoCorrer = (step, s) => step.Action == AutoCatalog.Wait ? solta.Task : Task.CompletedTask;
        e = new AutoEngine(w, r.Now);
        var fechou = new AutoEvent(AutoTrigger.Cs2Closed, r.Agora) { Exit = Cs2Exit.Normal };
        var preset = Minha("c2", AutoTrigger.Cs2Closed, AutoCatalog.Preset);
        var avisa = Minha("c3", AutoTrigger.Cs2Closed, AutoCatalog.Notify);
        var correr = e.Raise(fechou, [Idle(), preset, avisa]);
        var duranteAEspera = w.Feitos.ToList();
        solta.SetResult();
        runs = await correr;
        check("Combinadas: a espera do Idle não atrasa as outras do mesmo evento (correm logo, pela ordem da lista)",
            duranteAEspera.SequenceEqual(new[] { "wait:idle", "preset:c2", "notify:c3" }), string.Join(",", duranteAEspera));
        check("Combinadas: acabada a espera, o Idle liga, e o registo vem pela ordem da lista",
            w.Feitos.Last() == "idle:idle" && runs.Select(x => x.Id).SequenceEqual(new[] { "idle", "c2", "c3" }) && runs.All(x => x.End == RunEnd.Done),
            string.Join(" | ", runs.Select(x => x.Plain)));
        check("Combinadas: sem esperas, correm uma depois da outra, como antes (cada uma espera pela anterior)",
            Src("Core", "Automation", "AutoEngine.cs").Contains("await Task.WhenAny(task, waits.Task);")
            // Wait e "esperar que saia" (AutoCatalog.Waits) deixam a seguinte começar
            && Src("Core", "Automation", "AutoEngine.cs").Contains("if (AutoCatalog.Waits(step.Action)) waits?.Invoke();") && AutoCatalog.Waits(AutoCatalog.Wait), "");

        // Duas que mudam o preset em momentos diferentes que caem no fim da mesma partida: a que esperava pela partida corre primeiro,
        // as do fim da partida a seguir (a do fim da partida fica, mesmo acima na lista)
        w = new Mundo { Partida = true };
        e = new AutoEngine(w, r.Now);
        var noFim = Minha("c4", AutoTrigger.MatchEnded, AutoCatalog.Preset);
        var laggy = Laggy();
        for (var i = 0; i <= 2; i++) await e.Raise(Amostra(r.Agora.AddSeconds(30 * i), 200), [noFim, laggy]);
        w.Partida = false;
        await e.Raise(new AutoEvent(AutoTrigger.MatchEnded, r.Agora.AddMinutes(20)) { Unverified = true }, [noFim, laggy]);
        check("Combinadas: no fim da partida, o preset que esperava entra antes do da automação do fim da partida",
            w.Feitos.SequenceEqual(new[] { "notify:laggy", "preset:laggy", "preset:c4" }), string.Join(",", w.Feitos));

        // O aviso do editor quando duas mudam o preset no mesmo momento conta com as esperas: a que espera mais aplica por último
        AutoSetup ComEspera(string id, int? min, bool depoisDaPartida = false) => new()
        {
            Id = id, On = true, Trigger = AutoTrigger.Cs2Opened, WaitMinutes = 2,
            Steps = (min is { } m ? [new AutoStepSetup { Action = AutoCatalog.Wait, Minutes = m }] : new List<AutoStepSetup>())
                .Append(new AutoStepSetup { Action = AutoCatalog.Preset, Preset = Guid.NewGuid(), AfterMatch = depoisDaPartida }).ToList(),
        };
        // a de cima espera 5 min, a de baixo não: corre a de baixo primeiro e fica o preset da de cima
        var espera5 = MainWindow.PresetClash(ComEspera("e1", 5), 0, "Waits", [("Now", AutoCatalog.Of(ComEspera("e2", null)), 1, 2)], null);
        check("Combinadas: no aviso de presets, a que espera mais (um passo Wait) é a que fica, mesmo acima na lista",
            espera5 == "Now also changes the region preset at the same moment. Waits waits longest before its preset, so its preset stays.", espera5);
        // a outra tem um Wait sem minutos próprios e WaitMinutes 10: espera 10 min (não os 2 fixos), mais do que os 5 desta
        var outraDez = new AutoSetup
        {
            Id = "e2b", On = true, Trigger = AutoTrigger.Cs2Opened, WaitMinutes = 10,
            Steps = [new AutoStepSetup { Action = AutoCatalog.Wait }, new AutoStepSetup { Action = AutoCatalog.Preset, Preset = Guid.NewGuid() }],
        };
        var esperaDela = MainWindow.PresetClash(ComEspera("e1b", 5), 0, "Waits", [("Ten", AutoCatalog.Of(outraDez), 1, outraDez.WaitMinutes)], null);
        check("Combinadas: no aviso de presets, o Wait sem minutos da outra conta com o WaitMinutes dela (10), não com 2",
            esperaDela == "Ten also changes the region preset at the same moment. Ten waits longest before its preset, so its preset stays.", esperaDela);
        var semEspera = MainWindow.PresetClash(ComEspera("e3", null), 0, "Mine", [("Other", AutoCatalog.Of(ComEspera("e4", null)), 1, 2)], null);
        check("Combinadas: no aviso de presets, sem esperas fica a mais abaixo na lista (como antes)",
            semEspera?.EndsWith("Yours run in the order of this list, so the preset of Other stays.") == true, semEspera);
        var misturadas = MainWindow.PresetClash(ComEspera("e5", null, depoisDaPartida: true), 0, "After", [("Now", AutoCatalog.Of(ComEspera("e6", null)), 1, 2)], null);
        var todasDepois = MainWindow.PresetClash(ComEspera("e7", null, true), 0, "A", [("B", AutoCatalog.Of(ComEspera("e8", null, true)), 1, 2)], null);
        check("Combinadas: no aviso de presets, uma depois da partida e outra não: diz que pode variar; todas depois da partida: a ordem da lista",
            misturadas?.Contains("waits for the match to end, so which preset stays can vary") == true && todasDepois?.EndsWith("so the preset of B stays.") == true, misturadas);
        check("Combinadas: a espera antes do preset soma os Wait antes do último preset (sem minutos, os da automação)",
            MainWindow.PresetWait(AutoCatalog.Of(Minha("e9", AutoTrigger.Cs2Opened, AutoCatalog.Wait, AutoCatalog.Notify, AutoCatalog.Wait, AutoCatalog.Preset)), 7) == 4
            && MainWindow.PresetWait(AutoCatalog.Of(new AutoSetup { Id = "e10", Trigger = AutoTrigger.Cs2Opened, Steps = [new() { Action = AutoCatalog.Wait }, new() { Action = AutoCatalog.Preset }] }), 7) == 7
            && MainWindow.PresetWait(AutoCatalog.Of(ComEspera("e11", 3, true)), 2) == null, "");
    }

    // O mesmo evento duas vezes, um que chega enquanto o primeiro ainda corre, e um que chega atrasado
    static async Task Repetidos(Action<string, bool, string> check)
    {
        var r = new Relogio();
        var w = new Mundo(); var e = new AutoEngine(w, r.Now);
        await e.Raise(Banido(r.Agora), [Ban()]);
        var dup = await e.Raise(Banido(r.Agora), [Ban()]);
        // logo a seguir à corrida, o 2.º fica na janela de 30 s dela: é tomado como provocado por ela (o intervalo também o seguraria)
        check("Repetidos: o mesmo ban duas vezes muda o IP uma vez, e o 2.º diz porque não correu", w.Conta(AutoCatalog.ChangeIpRejoin) == 1
            && dup.Single().End == RunEnd.NotRun && (dup[0].Result.Contains("its own run") || dup[0].Result.Contains("waits at least")), dup.Single().Result);

        // O 2.º chega enquanto o 1.º pergunta no ecrã
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        List<AutoRun> segundo = null;
        var ban = Ban();
        w.AoPerguntar = async () => { segundo ??= await e.Raise(Banido(r.Agora.AddSeconds(2)) with { NeedsYes = true }, [ban]); };
        await e.Raise(Banido(r.Agora) with { NeedsYes = true }, [ban]);
        check("Repetidos: um ban repetido enquanto o 1.º pergunta no ecrã não corre (ainda está a correr), e só se muda o IP uma vez",
            w.Conta(AutoCatalog.ChangeIpRejoin) == 1 && w.Perguntas == 1 && segundo?.Single().Result.Contains("still running") == true, segundo?.FirstOrDefault()?.Result);

        // Fora de ordem: um evento mais antigo do que a última corrida (chegou atrasado) fica preso pelo intervalo, sem "ended ago"
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        await e.Raise(Banido(r.Agora), [Ban()]);
        var atrasado = await e.Raise(Banido(r.Agora.AddSeconds(-5)), [Ban()]);
        check("Repetidos: um evento atrasado (mais antigo do que a última corrida) fica preso pelo intervalo e diz há quanto, sem \"ended\"",
            w.Conta(AutoCatalog.ChangeIpRejoin) == 1 && atrasado.Single().Result.Contains("waits at least") && !atrasado[0].Result.Contains("ended"), atrasado.Single().Result);

        // Um fim de partida atrasado, já com outra partida a correr: o preset que esperava continua à espera
        w = new Mundo { Partida = true }; e = new AutoEngine(w, r.Now);
        var laggy = Laggy();
        for (var i = 0; i <= 2; i++) await e.Raise(Amostra(r.Agora.AddSeconds(30 * i), 200), [laggy]);
        await e.Raise(new AutoEvent(AutoTrigger.MatchEnded, r.Agora.AddMinutes(1)) { Unverified = true }, [laggy]);
        check("Repetidos: um fim de partida que chega com outra partida já a correr não solta o preset a meio dela",
            w.Conta(AutoCatalog.Preset) == 0 && e.Waiting == 1, string.Join(",", w.Feitos));
    }

    // Meia-noite: limites e janelas de horas que passam de um dia para o outro
    static async Task MeiaNoite(Action<string, bool, string> check)
    {
        var r = new Relogio { Agora = new DateTime(2026, 12, 5, 23, 59, 0) };
        var w = new Mundo(); var e = new AutoEngine(w, r.Now);
        await e.Raise(Banido(r.Agora), [Ban()]);
        r.Agora = new DateTime(2026, 12, 6, 0, 0, 30);
        var preso = await e.Raise(Banido(r.Agora), [Ban()]);
        r.Agora = new DateTime(2026, 12, 6, 0, 1, 30);
        await e.Raise(Banido(r.Agora), [Ban()]);
        check("Meia-noite: o intervalo de 2 min conta por cima da meia-noite", preso.Single().Result.Contains("waits at least") && w.Conta(AutoCatalog.ChangeIpRejoin) == 2,
            preso.Single().Result);

        // No máximo 3 por hora, de sábado para domingo
        var tres = Minha("m1", AutoTrigger.Cs2Opened, AutoCatalog.Notify);
        tres.PerHour = 3;
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        async Task<List<AutoRun>> Abre(DateTime at) { r.Agora = at; return await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, at), [tres]); }
        foreach (var min in new[] { 40, 50, 58 }) await Abre(new DateTime(2026, 12, 5, 23, min, 0));
        var quarta = await Abre(new DateTime(2026, 12, 6, 0, 5, 0));
        await Abre(new DateTime(2026, 12, 6, 0, 41, 0));
        check("Meia-noite: o máximo por hora conta as corridas de antes da meia-noite", quarta.Single().Result.Contains("3 times in the last hour") && w.Conta(AutoCatalog.Notify) == 4,
            quarta.Single().Result);

        // A noite de domingo acaba segunda de madrugada
        var domingo = Minha("m2", AutoTrigger.Cs2Opened, AutoCatalog.Notify);
        domingo.Conditions = [AutoCatalog.TimeCondition(22 * 60, 2 * 60), AutoCatalog.DaysCondition([DayOfWeek.Sunday])];
        var segunda = Minha("m3", AutoTrigger.Cs2Opened, AutoCatalog.Notify);
        segunda.Conditions = [AutoCatalog.TimeCondition(22 * 60, 2 * 60), AutoCatalog.DaysCondition([DayOfWeek.Monday])];
        var madrugada = new DateTime(2026, 12, 7, 1, 30, 0);   // segunda 01:30
        var runs = await new AutoEngine(new Mundo(), r.Now).Raise(new AutoEvent(AutoTrigger.Cs2Opened, madrugada), [domingo, segunda]);
        check("Meia-noite: segunda às 01:30 ainda é a noite de domingo (a semana dá a volta)", runs.Single(x => x.Id == "m2").End == RunEnd.Done
            && runs.Single(x => x.Id == "m3").End == RunEnd.NotRun, string.Join(" | ", runs.Select(x => x.Result)));
        runs = await new AutoEngine(new Mundo(), r.Now).Raise(new AutoEvent(AutoTrigger.Cs2Opened, new DateTime(2026, 12, 7, 2, 0, 0)), [domingo, segunda]);
        check("Meia-noite: às 02:00 em ponto a noite já acabou", runs.All(x => x.End == RunEnd.NotRun), "");
    }

    // A hora do PC muda: a hora de verão acaba (02:00 volta a 01:00) ou alguém acerta o relógio à mão
    static async Task HoraMudada(Action<string, bool, string> check)
    {
        // 25 out. 2026: fim da hora de verão na UE (às 02:00 de uma hora local o relógio volta à 01:00)
        var r = new Relogio { Agora = new DateTime(2026, 10, 25, 1, 59, 0) };
        var w = new Mundo(); var e = new AutoEngine(w, r.Now);
        var ban = Ban();
        await e.Raise(Banido(r.Agora), [ban]);
        r.Agora = new DateTime(2026, 10, 25, 1, 5, 0);   // 6 min depois, já com a hora mudada
        var logo = await e.Raise(Banido(r.Agora), [ban]);
        r.Agora = new DateTime(2026, 10, 25, 1, 8, 0);
        var depois = await e.Raise(Banido(r.Agora), [ban]);
        check("Hora mudada: com o relógio uma hora para trás, o intervalo conta a partir de agora e diz há quanto (sem \"ended\")",
            logo.Single().End == RunEnd.NotRun && logo[0].Result.Contains("waits at least") && !logo[0].Result.Contains("ended"), logo.Single().Result);
        check("Hora mudada: passado o intervalo corre (não fica presa uma hora)", depois.Single().End == RunEnd.Done && w.Conta(AutoCatalog.ChangeIpRejoin) == 2, depois.Single().Result);

        // O orçamento de IP cheio antes da mudança dura 10 min a partir dela, não 1 h 10 min
        r = new Relogio { Agora = new DateTime(2026, 10, 25, 1, 50, 0) };
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        for (var i = 0; i < 3; i++) { await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [Minha("h" + i, AutoTrigger.Cs2Opened, AutoCatalog.ChangeIp)]); r.Agora = r.Agora.AddMinutes(3); }
        r.Agora = new DateTime(2026, 10, 25, 1, 1, 0);
        var cheio = await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [Minha("h3", AutoTrigger.Cs2Opened, AutoCatalog.ChangeIp)]);
        r.Agora = new DateTime(2026, 10, 25, 1, 12, 0);
        await e.Raise(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), [Minha("h4", AutoTrigger.Cs2Opened, AutoCatalog.ChangeIp)]);
        check("Hora mudada: o orçamento de IP cheio continua cheio, e solta-se 10 min depois da mudança", cheio.Single().Result.Contains("changed the IP 3 times")
            && w.Conta(AutoCatalog.ChangeIp) == 4, string.Join(",", w.Feitos));

        // A causa: uma corrida acabada às 01:59 não "causa" um evento às 01:12 da hora nova
        r = new Relogio { Agora = new DateTime(2026, 10, 25, 1, 59, 0) };
        e = new AutoEngine(new Mundo(), r.Now);
        await e.Raise(Banido(r.Agora), [Ban()]);
        var antes = e.Stamp(new AutoEvent(AutoTrigger.Kicked, new DateTime(2026, 10, 25, 1, 59, 20)));
        var novo = e.Stamp(new AutoEvent(AutoTrigger.Kicked, new DateTime(2026, 10, 25, 1, 12, 0)));
        check("Hora mudada: um evento da hora nova (antes do fim da corrida) não é dela; um até 30 s depois continua a ser",
            novo.CausedBy == null && novo.Depth == 0 && antes.CausedBy == "ban", $"{novo.CausedBy} {antes.CausedBy}");

        // O relógio estava um mês à frente e foi acertado: a automação volta a correr passados minutos, não um mês
        r = new Relogio { Agora = new DateTime(2027, 1, 5, 20, 0, 0) };
        w = new Mundo(); e = new AutoEngine(w, r.Now);
        await e.Raise(Banido(r.Agora), [Ban()]);
        r.Agora = new DateTime(2026, 12, 5, 20, 0, 0);
        await e.Raise(Banido(r.Agora), [Ban()]);
        r.Agora = r.Agora.AddMinutes(3);
        await e.Raise(Banido(r.Agora), [Ban()]);
        check("Hora mudada: com o relógio acertado um mês para trás, corre outra vez passado o intervalo", w.Conta(AutoCatalog.ChangeIpRejoin) == 2, string.Join(",", w.Feitos));
    }

    // Suspensão: o PC dorme, ou o telemóvel some, e as amostras do ping param
    static async Task Suspensao(Action<string, bool, string> check)
    {
        var r = new Relogio();
        var w = new Mundo(); var e = new AutoEngine(w, r.Now);
        var laggy = Laggy();
        await e.Raise(Amostra(r.Agora, 200), [laggy]);
        r.Agora = r.Agora.AddHours(2);   // o PC dormiu 2 h
        await e.Raise(Amostra(r.Agora, 200), [laggy]);
        var aoAcordar = w.Conta(AutoCatalog.Notify);
        await e.Raise(Amostra(r.Agora.AddSeconds(30), 200), [laggy]);
        await e.Raise(Amostra(r.Agora.AddSeconds(60), 200), [laggy]);
        check("Suspensão: uma amostra alta antes de dormir e uma ao acordar não são 1 min de ping alto", aoAcordar == 0, string.Join(",", w.Feitos));
        check("Suspensão: depois de acordar, 1 min de amostras altas dispara como sempre", w.Conta(AutoCatalog.Notify) == 1, string.Join(",", w.Feitos));

        // Uma amostra que falta (uma medição a mais demorada) não recomeça a contagem
        w = new Mundo(); e = new AutoEngine(w, r.Now); laggy = Laggy();
        foreach (var s in new[] { 0, 30, 90 }) await e.Raise(Amostra(r.Agora.AddSeconds(s), 200), [laggy]);
        check("Suspensão: uma amostra em falta (60 s entre duas) não recomeça o minuto", w.Conta(AutoCatalog.Notify) == 1, string.Join(",", w.Feitos));

        // Com o relógio para trás a meio do ping alto, a contagem recomeça em vez de esperar pela hora antiga
        w = new Mundo(); e = new AutoEngine(w, r.Now); laggy = Laggy();
        var t0 = new DateTime(2026, 10, 25, 1, 59, 30);
        await e.Raise(Amostra(t0, 200), [laggy]);
        foreach (var s in new[] { 0, 30, 60 }) await e.Raise(Amostra(new DateTime(2026, 10, 25, 1, 0, 0).AddSeconds(s), 200), [laggy]);
        check("Suspensão: com o relógio uma hora para trás, 1 min de ping alto dispara (não espera pela hora antiga)", w.Conta(AutoCatalog.Notify) == 1, string.Join(",", w.Feitos));
    }

    // Testar sem fazer, no meio de tudo o resto: nunca corre um passo, nunca pergunta, nunca gasta limites
    static async Task TestarSemEfeitos(Action<string, bool, string> check)
    {
        var r = new Relogio();
        var w = new Mundo { Partida = true, Janela = false, Ocupado = "Join" };
        var e = new AutoEngine(w, r.Now);
        var guardou = 0; e.Changed += () => guardou++;
        var ban = Ban(); var laggy = Laggy(); var idle = Idle();
        var ip = Minha("t1", AutoTrigger.Cs2Opened, AutoCatalog.Wait, AutoCatalog.ChangeIp, AutoCatalog.NextAccount);
        // duas amostras altas antes, o teste a meio, e a terceira dispara à hora certa
        await e.Raise(Amostra(r.Agora, 200), [laggy]);
        await e.Raise(Amostra(r.Agora.AddSeconds(30), 200), [laggy]);
        for (var i = 0; i < 3; i++)
            foreach (var (s, ev) in new[] { (ban, Banido(r.Agora) with { NeedsYes = true }), (laggy, Amostra(r.Agora, 200)), (idle, new AutoEvent(AutoTrigger.Cs2Closed, r.Agora)), (ip, new AutoEvent(AutoTrigger.Cs2Opened, r.Agora) { Unverified = true }) })
                e.Test(s, ev);
        check("Testar: com partida, app escondida e um comando a correr, nenhum teste corre um passo, pergunta ou espera pela vez",
            w.Feitos.Count == 0 && w.Perguntas == 0 && w.Pausas == 0 && guardou == 0, string.Join(",", w.Feitos));
        check("Testar: os testes guardam só um registo por automação e nunca uma corrida a sério", e.Trace.Runs.Count(x => x.Test) == 4 && e.Trace.Last("ban") == null, "");
        w.Partida = false; w.Janela = true; w.Ocupado = null;
        await e.Raise(Amostra(r.Agora.AddSeconds(60), 200), [laggy]);
        var aSerio = await e.Raise(Banido(r.Agora), [ban]);
        check("Testar: depois dos testes o ping alto dispara à hora certa e o ban corre logo (nada gasto: intervalo, hora, orçamento, contagem do ping)",
            w.Conta(AutoCatalog.Notify) == 1 && aSerio.Single().End == RunEnd.Done && w.Conta(AutoCatalog.ChangeIpRejoin) == 1, string.Join(",", w.Feitos));

        // Testar enquanto um passo espera pelo fim da partida não o solta nem o tira da espera
        w = new Mundo { Partida = true }; e = new AutoEngine(w, r.Now); laggy = Laggy();
        for (var i = 0; i <= 2; i++) await e.Raise(Amostra(r.Agora.AddSeconds(30 * i), 200), [laggy]);
        e.Test(laggy, Amostra(r.Agora, 200));
        var esperava = e.Waiting;
        w.Partida = false;
        await e.Raise(new AutoEvent(AutoTrigger.Cs2Closed, r.Agora.AddMinutes(30)) { Exit = Cs2Exit.Normal }, [laggy]);
        check("Testar: com um preset à espera do fim da partida, o teste não o solta; o fim da partida solta-o", esperava == 1 && w.Conta(AutoCatalog.Preset) == 1, string.Join(",", w.Feitos));
    }

    // Ciclos: automações que se disparam umas às outras, depressa ou devagar
    static async Task Ciclos(Action<string, bool, string> check)
    {
        // A abre a partida, B fecha o CS2... cada passo provoca o evento da outra (5 s depois de acabar)
        var r = new Relogio();
        var w = new Mundo();
        var e = new AutoEngine(w, r.Now);
        var fila = new Queue<AutoEvent>();
        w.AoCorrer = (step, s) =>
        {
            fila.Enqueue(new AutoEvent(s.Key == "a" ? AutoTrigger.MatchStarted : AutoTrigger.Cs2Opened, r.Agora.AddSeconds(5)));
            return Task.CompletedTask;
        };
        var a = Minha("a", AutoTrigger.Cs2Opened, AutoCatalog.Notify);
        var b = Minha("b", AutoTrigger.MatchStarted, AutoCatalog.Notify);
        var lista = new List<AutoSetup> { a, b };
        fila.Enqueue(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora));
        var voltas = 0;
        while (fila.Count > 0 && voltas++ < 50)
        {
            var ev = fila.Dequeue();
            r.Agora = ev.At;
            await e.Raise(ev, lista);
        }
        check("Ciclos: duas que se disparam uma à outra (depressa) param sozinhas, no máximo 3 corridas", w.Feitos.Count <= 3 && fila.Count == 0 && voltas < 10,
            string.Join(",", w.Feitos));

        // Devagar (cada evento 45 s depois, fora da janela de 30 s): o intervalo, o máximo por hora e o orçamento de IP seguram-nas
        w = new Mundo(); e = new AutoEngine(w, r.Now); fila.Clear();
        w.AoCorrer = (step, s) =>
        {
            fila.Enqueue(new AutoEvent(s.Key == "c" ? AutoTrigger.MatchStarted : AutoTrigger.Cs2Opened, r.Agora.AddSeconds(45)));
            return Task.CompletedTask;
        };
        var c = Minha("c", AutoTrigger.Cs2Opened, AutoCatalog.NextAccount);
        var d = Minha("d", AutoTrigger.MatchStarted, AutoCatalog.NextAccount);
        var inicio = r.Agora;
        fila.Enqueue(new AutoEvent(AutoTrigger.Cs2Opened, r.Agora));
        voltas = 0;
        while (voltas++ < 500)
        {
            var ev = fila.Count > 0 ? fila.Dequeue() : new AutoEvent(voltas % 2 == 0 ? AutoTrigger.MatchStarted : AutoTrigger.Cs2Opened, r.Agora.AddSeconds(45));
            r.Agora = ev.At;
            if (r.Agora - inicio > TimeSpan.FromHours(1)) break;
            await e.Raise(ev, [c, d]);
        }
        check("Ciclos: devagar, numa hora, no máximo 3 trocas em cada 10 min (o orçamento partilhado)", w.Feitos.Count <= 18, w.Feitos.Count.ToString());
        check("Ciclos: devagar, nenhuma passa do seu máximo por hora (6)", w.Feitos.Count(x => x.EndsWith(":c")) <= 6 && w.Feitos.Count(x => x.EndsWith(":d")) <= 6,
            string.Join(",", w.Feitos));
    }

    // Nada a meio de uma partida
    static async Task Partida(Action<string, bool, string> check)
    {
        var r = new Relogio();
        // Cada ação que muda o IP ou a conta, em cada gatilho que não é um kick, com uma partida a correr: nada corre
        var cortes = new[] { AutoCatalog.ChangeIp, AutoCatalog.ChangeIpRejoin, AutoCatalog.NextAccount };
        var gatilhos = new[]
        {
            new AutoEvent(AutoTrigger.Cs2Opened, r.Agora), new AutoEvent(AutoTrigger.MatchStarted, r.Agora),
            new AutoEvent(AutoTrigger.MatchEnded, r.Agora), new AutoEvent(AutoTrigger.LinkSample, r.Agora) { PingMs = 50 },
            new AutoEvent(AutoTrigger.Cs2Closed, r.Agora) { Exit = Cs2Exit.Normal },
        };
        var w = new Mundo { Partida = true };
        var n = 0;
        foreach (var g in gatilhos)
            foreach (var corte in cortes)
            {
                var e = new AutoEngine(w, r.Now);
                var s = Minha("p" + n++, g.Trigger, AutoCatalog.Notify, corte);
                if (g.Trigger == AutoTrigger.LinkSample) { s.PingMs = 40; }
                for (var i = 0; i <= 2; i++) await e.Raise(g with { At = r.Agora.AddSeconds(30 * i) }, [s]);
            }
        check("Partida: nenhuma troca de IP ou de conta corre com uma partida a correr, em nenhum gatilho", w.Feitos.All(x => x.StartsWith("notify:")) && w.Feitos.Count >= 15,
            string.Join(",", w.Feitos.Where(x => !x.StartsWith("notify:"))));

        // Um fim de partida que só o GSI disse, com a app escondida: o preset não se perde, espera pelo CS2 fechar
        w = new Mundo { Partida = true, Janela = false, Consola = null };
        var eng = new AutoEngine(w, r.Now);
        var laggy = Laggy();
        for (var i = 0; i <= 2; i++) await eng.Raise(Amostra(r.Agora.AddSeconds(30 * i), 200), [laggy]);
        w.Partida = false;
        await eng.Raise(new AutoEvent(AutoTrigger.MatchEnded, r.Agora.AddMinutes(30)) { Unverified = true }, [laggy]);
        var aindaEspera = eng.Waiting;
        var semPreset = w.Conta(AutoCatalog.Preset) == 0 && w.Perguntas == 0;
        w.Consola = true;
        await eng.Raise(new AutoEvent(AutoTrigger.Cs2Closed, r.Agora.AddMinutes(40)) { Exit = Cs2Exit.Normal }, [laggy]);
        check("Partida: um fim só do GSI com a app escondida não aplica o preset nem o perde (continua à espera)", aindaEspera == 1 && semPreset, $"{aindaEspera} {string.Join(",", w.Feitos)}");
        check("Partida: depois, o CS2 a fechar aplica o preset que esperava", w.Conta(AutoCatalog.Preset) == 1 && eng.Waiting == 0, string.Join(",", w.Feitos));
        // Um passo que não mexe na rede não fica preso por isso
        w = new Mundo { Partida = true, Janela = false, Consola = null };
        eng = new AutoEngine(w, r.Now);
        var aviso = new AutoSetup { Id = "p-av", On = true, Trigger = AutoTrigger.MatchStarted, Steps = [new() { Action = AutoCatalog.Notify, AfterMatch = true }] };
        await eng.Raise(new AutoEvent(AutoTrigger.MatchStarted, r.Agora), [aviso]);
        w.Partida = false;
        await eng.Raise(new AutoEvent(AutoTrigger.MatchEnded, r.Agora.AddMinutes(30)) { Unverified = true }, [aviso]);
        check("Partida: um aviso que esperava pelo fim da partida sai com o fim só do GSI, mesmo com a app escondida", w.Conta(AutoCatalog.Notify) == 1 && eng.Waiting == 0, string.Join(",", w.Feitos));

        // Parada depois de falhas enquanto esperava: o preset não entra
        w = new Mundo { Partida = true }; eng = new AutoEngine(w, r.Now); laggy = Laggy();
        for (var i = 0; i <= 2; i++) await eng.Raise(Amostra(r.Agora.AddSeconds(30 * i), 200), [laggy]);
        laggy.Paused = true;
        w.Partida = false;
        await eng.Raise(new AutoEvent(AutoTrigger.Cs2Closed, r.Agora.AddMinutes(30)) { Exit = Cs2Exit.Normal }, [laggy]);
        check("Partida: parada depois de falhas enquanto esperava pelo fim da partida, o preset não entra", w.Conta(AutoCatalog.Preset) == 0, string.Join(",", w.Feitos));

        // Num servidor da Valve com os dados da partida desligados, a consola chega para dizer que há partida
        check("Partida: num servidor da Valve (consola) conta como partida, mesmo sem os dados da partida do CS2",
            MainWindow.InMatchNow(false, true, false, true) && MainWindow.InMatchNow(false, true, true, false) && MainWindow.InMatchNow(true, false, false, false)
            && !MainWindow.InMatchNow(false, false, true, true) && !MainWindow.InMatchNow(false, true, false, false), "");
        check("Partida: o motor lê a partida com a consola da Valve", Src("Views", "MainWindow.Automation.cs")
            .Contains("public bool InMatch => InMatchNow(w._match.InMatch, Steam.Cs2Running, w._consoleServer != null, w._kicks.OnValve);"), "");
    }
}
