#nullable enable
using System.IO;
using System.Reflection;
using SRT;
using SRT.Core;
using Doing = SRT.Core.UpdateRetry.Doing;
using Step = SRT.Core.UpdateRetry.Step;

// Porque é que uma versão automática ainda não se instalou, dito no Log: uma linha quando a razão muda. A razão calcula-se à parte da
// decisão, por isso comparam-se as duas em todos os casos: nunca há uma razão para o que se instala, nem silêncio para o que espera.
static class PorqueEsperaTests
{
    const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const string Idade = "not downloaded by itself yet: it was last changed on GitHub less than 24 hours ago.";
    static readonly DateTimeOffset Agora = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    static void Poe(object o, string nome, object? v) => o.GetType().GetField(nome, Inst)!.SetValue(o, v);
    static void Chama(object o, string nome, object a) => o.GetType().GetMethod(nome, Inst)!.Invoke(o, [a]);

    static Updater.Release Com(double horas, string versao = "99.1.0") => Updater.FromTag("v" + versao) with
        { Since = Agora.AddHours(-horas), AnsweredAt = Agora, ExeUrl = "https://x/e", ShaUrl = "https://x/s", SigUrl = "https://x/g" };

    public static void Run(Action<string, bool, string> check)
    {
        DuasContas(check);
        NaJanela(check);
    }

    // ------------------------------------------------------------ A razão e a decisão nunca se afastam

    static void DuasContas(Action<string, bool, string> check)
    {
        // A espera: tudo o que pode estar a decorrer, uma coisa de cada vez, com e sem jogo, ecrã inteiro e proteção
        var k = new UpdateRetry.Kept("99.1.0", new string('a', 64), Agora.UtcDateTime.AddHours(-3), Agora.UtcDateTime.AddHours(-3), 0, Auto: true);
        var coisas = typeof(Doing).GetProperties().Where(p => p.PropertyType == typeof(bool)).ToList();
        var mal = new List<string>();
        var vistos = 0;
        foreach (var coisa in coisas.Prepend(null))
            foreach (var protecao in new[] { false, true })
                foreach (var jogo in new[] { false, true })
                    foreach (var ecra in new[] { false, true })
                    {
                        var d = new Doing(Protection: protecao);
                        coisa?.SetValue(d, true);
                        var m = new UpdateRetry.Moment(Agora.UtcDateTime, "1.2.6", TimeSpan.FromMinutes(6), null, true, jogo || ecra, UpdateRetry.Quiet(d), Automatic: true, OnHomeNet: true);
                        var pergunta = UpdateRetry.Decide(k, m) == Step.Ask;
                        var instala = UpdateRetry.Decide(k, m with { Accepted = true }, null, Com(48)) == Step.Install;
                        var razao = UpdateRetry.WhyWaits(d, jogo, ecra);
                        vistos++;
                        if (pergunta != instala || instala != (razao == null)) mal.Add($"{coisa?.Name} proteção={protecao} jogo={jogo} ecrã={ecra}: {instala} {razao}");
                    }
        check("Porque espera: há uma razão sempre que a decisão é esperar, e nenhuma quando é instalar", mal.Count == 0 && vistos == (coisas.Count + 1) * 8 && coisas.Count > 15, string.Join("; ", mal.Take(5)));

        check("Porque espera: proteção ligada", UpdateRetry.WhyWaits(new(Protection: true), false, false) == "protection is on", "");
        check("Porque espera: um jogo aberto", UpdateRetry.WhyWaits(new(), true, false) == "a game is open" && UpdateRetry.WhyWaits(new(), true, true) == "a game is open", "");
        check("Porque espera: só uma janela em ecrã inteiro não é um jogo", UpdateRetry.WhyWaits(new(), false, true) == "something is in full screen", "");
        check("Porque espera: a app em uso", UpdateRetry.WhyWaits(new(InUse: true), false, false) == "the app is in use or busy", "");
        check("Porque espera: duas razões ao mesmo tempo dizem-se as duas", UpdateRetry.WhyWaits(new(Protection: true), true, false) == "protection is on and a game is open", "");

        // As 24 horas: só quando a idade é a única coisa que falta
        (string Nome, Updater.Release R, bool SoIdade)[] casos =
        [
            ("de há 23 h", Com(23), true), ("de há 25 h", Com(25), false), ("de há 24 h certas", Com(24), false),
            ("de há 23 h com um \"-\" no número", Com(23, "99.1.0-beta.1"), false), ("de há 23 h marcada como de teste", Com(23) with { Test = true }, false),
            ("sem a data de saída", Com(23) with { Since = null }, false), ("sem a hora do GitHub", Com(23) with { AnsweredAt = null }, false),
            ("de há 23 h sem a assinatura", Com(23) with { SigUrl = null }, false), ("de há 23 h que não é mais nova", Com(23, "1.2.6"), false),
        ];
        foreach (var (nome, r, soIdade) in casos)
            check("Porque espera, as 24 h: " + nome, UpdateAuto.OnlyTooNew(r, "1.2.6") == soIdade && !(soIdade && UpdateAuto.MayDownload(r, "1.2.6")), $"{UpdateAuto.OnlyTooNew(r, "1.2.6")} {UpdateAuto.MayDownload(r, "1.2.6")}");
        // Passada a idade, a mesma versão descarrega-se: era mesmo só isso
        check("Porque espera, as 24 h: a mesma, um dia depois, descarrega-se", casos.Where(c => c.SoIdade).All(c => UpdateAuto.MayDownload(c.R with { AnsweredAt = Agora.AddDays(1) }, "1.2.6")), "");
        check("Porque espera, as 24 h: sem resposta do GitHub não há razão nem erro", !UpdateAuto.OnlyTooNew(null!, "1.2.6"), "");
    }

    // ------------------------------------------------------------ Na janela: uma linha no Log quando a razão muda

    static void NaJanela(Action<string, bool, string> check)
    {
        var (olha, frente, ro) = (RegionGame.Look, FullScreen.Front, Paths.ReadOnly);
        Exception? erro = null;
        var ditas = new List<string>();
        var passos = new List<(string Nome, string[] Quer, string[] Deu)>();
        var th = new Thread(() =>
        {
            var este = Environment.CurrentManagedThreadId;
            void Linha(LogEntry e) { if (Environment.CurrentManagedThreadId == este) ditas.Add(e.Text); }
            try
            {
                RegionGame.Look = _ => false;
                FullScreen.Front = () => IntPtr.Zero;
                Paths.ReadOnly = true;   // sem ficheiro, o Log passa cada linha tal como veio: o que ele próprio junta (a mesma linha seguida) não esconde uma repetição
                Log.Added += Linha;
                var w = TentarMaisTardeTests.Janela();
                var k = new UpdateRetry.Kept("99.1.0", new string('a', 64), Agora.UtcDateTime, Agora.UtcDateTime, 0, Auto: true);
                void Passo(string nome, Action faz, params string[] quer) { ditas.Clear(); faz(); passos.Add((nome, quer, ditas.ToArray())); }
                void Espera() => Chama(w, "LogWhyItWaits", k);
                const string E = "Update 99.1.0: downloaded, not installed yet: ";

                Passo("nada a decorrer, nada a dizer", Espera);
                Poe(w, "_protOn", true);
                Passo("com a proteção ligada, duas verificações seguidas dão uma só linha", () => { Espera(); Espera(); }, E + "protection is on.");
                RegionGame.Look = _ => true;
                Passo("abre-se um jogo: a razão mudou, diz-se outra vez", () => { Espera(); Espera(); }, E + "protection is on and a game is open.");
                Poe(w, "_protOn", false);
                Passo("fica só o jogo", Espera, E + "a game is open.");
                RegionGame.Look = _ => false;
                Poe(w, "_profBusy", true);
                Passo("a app ocupada", Espera, E + "the app is in use or busy.");
                Poe(w, "_profBusy", false);
                Passo("sem razão nenhuma cala-se, e a mesma razão mais tarde volta a dizer-se", () => { Espera(); Poe(w, "_profBusy", true); Espera(); }, E + "the app is in use or busy.");
                Passo("uma que se aceitou com um clique não passa por aqui", () => Chama(w, "LogWhyItWaits", k with { Auto = false, Tries = 1 }));

                Passo("menos de 24 h, duas verificações seguidas dão uma só linha", () => { Chama(w, "LogTooNew", Com(23)); Chama(w, "LogTooNew", Com(23.5)); }, "Update 99.1.0: " + Idade);
                Passo("já com 24 h não diz nada", () => Chama(w, "LogTooNew", Com(25)));
                Passo("nem quando falta outra coisa", () => { Chama(w, "LogTooNew", Com(23, "99.1.0-beta.1")); Chama(w, "LogTooNew", Com(23) with { Since = null }); Chama(w, "LogTooNew", Com(23) with { ShaUrl = null }); });
            }
            catch (Exception ex) { erro = ex; }
            finally { Log.Added -= Linha; (RegionGame.Look, FullScreen.Front, Paths.ReadOnly) = (olha, frente, ro); }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        check("Porque espera, no Log: os cenários correram até ao fim", erro == null && passos.Count == 10, erro?.ToString() ?? passos.Count.ToString());
        foreach (var (nome, quer, deu) in passos) check("Porque espera, no Log: " + nome, deu.SequenceEqual(quer), string.Join(" | ", deu));

        // Pelo código, porque as duas verificações a sério perguntam à rede deste PC e ao GitHub
        string Fonte(string f) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", f));
        check("Porque espera, no Log: é o que as duas verificações dizem antes de desistirem",
            Fonte("MainWindow.UpdateRetry.cs").Contains("case not UpdateRetry.Step.Ask: LogWhyItWaits(kept); return;")
            && Fonte("MainWindow.UpdateAuto.cs") is var f && f.IndexOf("            LogTooNew(latest);", StringComparison.Ordinal) is var i && i > 0
            && f.IndexOf("if (!UpdateAuto.MayDownload(latest, AppInfo.Version))", StringComparison.Ordinal) is var j && j > i && j - i < 60, "");
    }
}
