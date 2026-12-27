#nullable enable
using System.ComponentModel;
using System.IO;
using SRT;
using SRT.Core;

// O Update pergunta ao Windows se deixa arrancar o exe novo antes de mudar o nome a seja o que for. Dantes o exe aberto passava a .old
// primeiro: com a recusa, a app aberta já não conseguia carregar as partes que ainda não tinha usado e falhava ao mexer o rato.
static class SondaArranqueTests
{
    const string Velha = "versão velha", Nova = "versão nova", Sobra = "uma sobra antiga";

    sealed class Pasta : IDisposable
    {
        public readonly string Dir = Directory.CreateTempSubdirectory("sonda-").FullName;
        public string Exe => Path.Combine(Dir, "app.exe");
        public string Novo => Path.Combine(Dir, "app.new.exe");
        public string Old => Exe + ".old";
        public string Sha => Updater.Sha256Of(Novo);
        public readonly List<TimeSpan> Esperas = new();
        public int Perguntas, Arranques, Pedidos;
        public Pasta() { File.WriteAllText(Exe, Velha); File.WriteAllText(Novo, Nova); File.WriteAllText(Old, Sobra); }
        public Updater.InstallSteps Passos(Func<int, int> resposta, Action? arranca = null) => new(
            Ask: _ => resposta(++Perguntas), Waits: Updater.BlockedWaits, Sleep: Esperas.Add, Retrying: (_, _) => { },
            Start: () => { Arranques++; arranca?.Invoke(); }, RestoreAtReboot: (_, _) => { Pedidos++; return true; });
        /// <summary>Nada mudou: os três ficheiros iguais byte a byte, e nem o pedido ao Windows para o arranque do PC se fez.</summary>
        public bool Intacta => File.ReadAllText(Exe) == Velha && File.ReadAllText(Novo) == Nova && File.ReadAllText(Old) == Sobra && Pedidos == 0 && Arranques == 0;
        public bool Instalada => File.ReadAllText(Exe) == Nova && File.ReadAllText(Old) == Velha && !File.Exists(Novo) && Arranques == 1;
        public void Dispose() { try { Directory.Delete(Dir, true); } catch { } }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern uint SuspendThread(IntPtr thread);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern uint WaitForSingleObject(IntPtr h, uint ms);

    static Exception? Erro(Action a) { try { a(); return null; } catch (Exception e) { return e; } }

    public static void Run(Action<string, bool, string> check)
    {
        void Case(string name, Func<bool> run)
        {
            try { check("Sonda: " + name, run(), ""); }
            catch (Exception e) { check("Sonda: " + name, false, e.GetBaseException().GetType().Name + ": " + e.GetBaseException().Message); }
        }

        // ---- A proteção que a versão nova recebe é a do momento em que arranca
        string? Arranca(bool noClique, bool noFim)
        {
            using var p = new Pasta();
            string? args = null;
            Exception? erro = null;
            var th = new Thread(() =>
            {
                try
                {
                    var w = TentarMaisTardeTests.Janela();
                    var campo = typeof(MainWindow).GetField("_protOn", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                    var despede = typeof(MainWindow).GetMethod("LeaveForNew", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                    campo.SetValue(w, noClique);
                    var passos = Updater.StepsFor(a => args = a, () => (string)despede.Invoke(w, [(Action)(() => { })])!) with
                    {
                        // O Windows recusa uma vez; na espera, a pessoa liga (ou desliga) a proteção
                        Ask = _ => ++p.Perguntas == 1 ? 4551 : 0, Sleep = t => { p.Esperas.Add(t); campo.SetValue(w, noFim); }, RestoreAtReboot = (_, _) => true,
                    };
                    Updater.InstallAt(p.Exe, p.Novo, p.Old, p.Sha, passos);
                }
                catch (Exception e) { erro = e; }
            });
            th.SetApartmentState(ApartmentState.STA);
            th.Start();
            th.Join();
            if (erro != null) throw erro;
            return p.Perguntas == 2 && p.Esperas.Count == 1 ? args : null;
        }
        Case("recusado uma vez e com a proteção ligada na espera, a versão nova arranca com --on", () => Arranca(false, true) == "--updated --on");
        Case("sem mudar nada na espera, arranca como estava", () => Arranca(false, false) == "--updated --off" && Arranca(true, true) == "--updated --on");
        Case("desligada na espera, arranca com --off", () => Arranca(true, false) == "--updated --off");

        // ---- A ordem do Install
        Case("aceite, troca os ficheiros e arranca, sem esperas", () =>
        {
            using var p = new Pasta();
            Updater.InstallAt(p.Exe, p.Novo, p.Old, p.Sha, p.Passos(_ => 0));
            return p.Instalada && p.Perguntas == 1 && p.Esperas.Count == 0;
        });
        Case("recusado duas vezes e depois aceite, instala, e até lá nada mudou de nome", () =>
        {
            using var p = new Pasta();
            var intacta = true;
            Updater.InstallAt(p.Exe, p.Novo, p.Old, p.Sha, p.Passos(n => { intacta &= p.Intacta; return n < 3 ? 4551 : 0; }));
            return intacta && p.Instalada && p.Perguntas == 3 && p.Esperas.SequenceEqual(Updater.BlockedWaits.Take(2));
        });
        Case("recusado sempre, o exe, o .old e o exe novo ficam iguais byte a byte", () =>
        {
            using var p = new Pasta();
            var e = Erro(() => Updater.InstallAt(p.Exe, p.Novo, p.Old, p.Sha, p.Passos(_ => 4551)));
            return e is Win32Exception { NativeErrorCode: 4551 } && Updater.BlockedByWindows(e) && p.Intacta && p.Perguntas == Updater.BlockedWaits.Length + 1;
        });
        Case("outro erro do Windows sai logo, sem tentar outra vez nem mexer em nada", () =>
        {
            using var p = new Pasta();
            var e = Erro(() => Updater.InstallAt(p.Exe, p.Novo, p.Old, p.Sha, p.Passos(_ => 5)));
            return e is Win32Exception { NativeErrorCode: 5 } && p.Intacta && p.Perguntas == 1 && p.Esperas.Count == 0;
        });
        Case("se a própria pergunta rebenta, segue para o arranque a sério (não deixa de atualizar para sempre)", () =>
        {
            using var p = new Pasta();
            Updater.InstallAt(p.Exe, p.Novo, p.Old, p.Sha, p.Passos(_ => throw new DllNotFoundException("x")));
            return p.Instalada && p.Perguntas == 1;
        });
        Case("um ficheiro que não bate com o SHA-256 nem chega a ser perguntado", () =>
        {
            using var p = new Pasta();
            var e = Erro(() => Updater.InstallAt(p.Exe, p.Novo, p.Old, new string('a', 64), p.Passos(_ => 0)));
            return e is InvalidDataException && p.Intacta && p.Perguntas == 0;
        });
        Case("durante a pergunta ninguém consegue escrever nem apagar o exe novo", () =>
        {
            using var p = new Pasta();
            bool escreve = true, apaga = true;
            Updater.InstallAt(p.Exe, p.Novo, p.Old, p.Sha, p.Passos(_ =>
            {
                escreve = Erro(() => File.WriteAllText(p.Novo, "outra coisa")) == null;
                apaga = Erro(() => File.Delete(p.Novo)) == null;
                return 0;
            }));
            return !escreve && !apaga && p.Instalada;
        });
        Case("aceite na pergunta mas recusado no arranque a sério, a versão de antes volta logo ao nome dela", () =>
        {
            using var p = new Pasta();
            var e = Erro(() => Updater.InstallAt(p.Exe, p.Novo, p.Old, p.Sha, p.Passos(_ => 0, () => throw new Win32Exception(4551))));
            return Updater.BlockedByWindows(e) && File.ReadAllText(p.Exe) == Velha && File.ReadAllText(p.Novo) == Nova && !File.Exists(p.Old)
                && p.Arranques == 1 && p.Esperas.Count == 0;
        });

        // ---- A recusa toda (4551 nas 4 tentativas), como o Update a corre: numa janela com Dispatcher, o Install fora dela
        Case("recusado nas 4 tentativas: a janela não prende, o Log não fica em branco nem repetido, e tudo continua como estava", () =>
        {
            using var p = new Pasta();
            var erros = new List<string>();
            void Ouve(LogEntry e) { if (e.Level == LogLevel.Error) lock (erros) erros.Add(e.Text); }
            int janela = 0, foraDaJanela = 0, batidas = 0, batidasNaRecusa = 0, avisos = 0, renomeados = 0;
            Exception? falha = null;
            var t = new Thread(() =>
            {
                janela = Environment.CurrentManagedThreadId;
                var d = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                var relogio = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(10), System.Windows.Threading.DispatcherPriority.Normal, (_, _) => batidas++, d);
                d.InvokeAsync(async () =>
                {
                    var passos = p.Passos(_ => 0) with
                    {
                        // cada pergunta e cada espera demora: se corresse na janela, o relógio dela parava
                        Ask = _ => { p.Perguntas++; if (Environment.CurrentManagedThreadId != janela) foraDaJanela++; if (!p.Intacta) renomeados++; Thread.Sleep(60); return 4551; },
                        Sleep = e => { p.Esperas.Add(e); if (Environment.CurrentManagedThreadId != janela) foraDaJanela++; Thread.Sleep(60); },
                        Retrying = (_, _) => d.Invoke(() => avisos++),   // a linha de progresso escreve-se na janela
                    };
                    try { await Task.Run(() => Updater.InstallAt(p.Exe, p.Novo, p.Old, p.Sha, passos)); }
                    catch (Exception e) { falha = e; }
                    batidasNaRecusa = batidas;
                    relogio.Stop();
                    d.InvokeShutdown();
                });
                System.Windows.Threading.Dispatcher.Run();
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            Log.Added += Ouve;
            try
            {
                t.Start();
                if (!t.Join(20000)) return false;
                if (falha != null) Log.Error(UpdateFailure.LogLine(falha, "1.3.0", "1.2.5"));   // a linha que o Update escreve
            }
            finally { Log.Added -= Ouve; }
            var diz = MainWindow.UpdateFailureSays(falha!, "1.2.5", later: true);
            var soltou = p.Arranques;   // as teclas e o trinco só se largam dentro do arranque (o beforeStart do Install)
            var igual = p.Intacta;
            // Carregar outra vez em Update: a mesma pasta instala quando o Windows já aceita
            Updater.InstallAt(p.Exe, p.Novo, p.Old, p.Sha, p.Passos(_ => 0));
            return p.Perguntas == 5 && foraDaJanela == 7 && avisos == 3 && batidasNaRecusa >= 5 && renomeados == 0
                && Updater.WindowsBlockCode(falha) == 4551 && igual && soltou == 0 && p.Instalada
                && erros.Count(e => e.Contains("1.3.0")) == 1 && erros.All(e => !string.IsNullOrWhiteSpace(e)) && erros.Distinct().Count() == erros.Count
                && erros.Any(e => e.Contains("Smart App Control") && e.Contains("Windows error 4551")) && diz.StartsWith("Windows is blocking Pickroute for now.") && !diz.Contains("That didn't work") && !diz.Contains('?');
        });
        Case("as teclas e o trinco só se largam no arranque a sério, depois de o Windows aceitar", () =>
        {
            var src = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "Updater.cs"));
            var install = src[src.IndexOf("public static void Install(", StringComparison.Ordinal)..src.IndexOf("public sealed record InstallSteps(", StringComparison.Ordinal)];
            var start = install.IndexOf("Start: () =>", StringComparison.Ordinal);
            return start > 0 && install.IndexOf("beforeStart?.Invoke();", StringComparison.Ordinal) > start && install.Split("beforeStart?.Invoke()").Length == 2;
        });

        // ---- O processo suspenso: acaba sempre, e as pegas fecham-se sempre
        (List<string> Feito, StartProbe.Native N) Falso(IntPtr processo, int erro, Func<bool>? acaba = null)
        {
            var feito = new List<string>();
            return (feito, new(_ => (processo, processo == 0 ? 0 : 22, erro), h => { feito.Add("acaba " + h); return acaba?.Invoke() ?? true; }, h => feito.Add("fecha " + h)));
        }
        Case("aceite, acaba o processo e fecha as duas pegas", () =>
        {
            var (feito, n) = Falso(11, 0);
            return StartProbe.Ask("x", n) == 0 && feito.SequenceEqual(new[] { "acaba 11", "fecha 22", "fecha 11" });
        });
        Case("recusado, dá o código do Windows e não há nada para fechar", () =>
        {
            var (feito, n) = Falso(0, 4551);
            return StartProbe.Ask("x", n) == 4551 && feito.Count == 0;
        });
        Case("recusado sem código nunca conta como aceite", () => StartProbe.Ask("x", Falso(0, 0).N) != 0);
        Case("se acabar o processo falhar ou rebentar, as pegas fecham-se na mesma", () =>
        {
            var (a, na) = Falso(11, 0, () => false);
            var (b, nb) = Falso(11, 0, () => throw new InvalidOperationException("x"));
            return StartProbe.Ask("x", na) == 0 && Erro(() => StartProbe.Ask("x", nb)) != null
                && a.TakeLast(2).SequenceEqual(new[] { "fecha 22", "fecha 11" }) && b.TakeLast(2).SequenceEqual(new[] { "fecha 22", "fecha 11" });
        });
        Case("o caminho vai entre aspas e um caminho com aspas é recusado", () =>
            StartProbe.CommandLine(@"C:\Program Files\Pickroute\a.exe") == "\"C:\\Program Files\\Pickroute\\a.exe\"" && Erro(() => StartProbe.CommandLine("a\" b")) is ArgumentException);

        // ---- Com o Windows a sério
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Case("com um exe do Windows é aceite, e o processo já acabou quando responde", () =>
        {
            IntPtr visto = 0;
            var acabou = false;
            var n = StartProbe.Real with { Create = f => { var r = StartProbe.Real.Create(f); visto = r.Process; return r; }, End = h => acabou = StartProbe.Real.End(h) };
            return StartProbe.Ask(cmd, n) == 0 && visto != 0 && acabou;
        });
        Case("o processo nasce parado e continua parado até acabar: nenhum código do exe novo corre", () =>
        {
            // O SuspendThread diz quantas vezes a thread já estava parada: 1 é a do CREATE_SUSPENDED, 0 era um processo a correr
            uint aoNascer = 99, antesDeAcabar = 99;
            var viva = false;
            IntPtr thread = 0;
            var n = StartProbe.Real with
            {
                Create = f => { var r = StartProbe.Real.Create(f); thread = r.Thread; aoNascer = SuspendThread(thread); return r; },
                End = h => { viva = WaitForSingleObject(h, 0) != 0; antesDeAcabar = SuspendThread(thread); return StartProbe.Real.End(h); },
            };
            return StartProbe.Ask(cmd, n) == 0 && aoNascer == 1 && antesDeAcabar == 2 && viva;
        });
        Case("um ficheiro que não é um programa dá o erro do Windows, e o ficheiro pode mudar de nome a seguir", () =>
        {
            using var p = new Pasta();
            var code = StartProbe.Ask(p.Novo);
            File.Move(p.Novo, p.Novo + "2");
            return code != 0 && !Updater.WindowsBlockCodes.Contains(code);
        });
        Case("um exe com o ficheiro preso para leitura (como o Install o tem) também se pergunta", () =>
        {
            using var hold = new FileStream(cmd, FileMode.Open, FileAccess.Read, FileShare.Read);
            return StartProbe.Ask(cmd) == 0;
        });
    }
}
