#nullable enable
using System.ComponentModel;
using System.IO;
using SRT;
using SRT.Core;

// O Smart App Control do Windows recusa às vezes o exe novo à primeira e deixa-o arrancar segundos depois (no PC que o mostrou: recusa
// às 00:04:44, o mesmo arranque passou às 00:04:59). O Update dava erro e era preciso clicar outra vez: agora tenta outra vez sozinho.
static class NovaTentativaTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Between(string s, string from, string to)
    {
        var a = s.IndexOf(from, StringComparison.Ordinal);
        if (a < 0) return "";
        var b = s.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        return b < 0 ? s[a..] : s[a..b];
    }

    // O erro que o Process.Start dá quando o Windows recusa o exe
    static Win32Exception Recusa(int code = 4551) => new(code, "An Application Control policy has blocked this file.");

    public static void Run(Action<string, bool, string> check)
    {
        void Case(string name, Func<bool> run)
        {
            try { check(name, run(), ""); }
            catch (Exception e) { check(name, false, e.GetBaseException().GetType().Name + ": " + e.GetBaseException().Message); }
        }

        Case("Nova tentativa: recusado duas vezes e aceite à terceira, arranca sem erro, com as esperas de BlockedWaits", () =>
        {
            var tries = 0;
            var slept = new List<TimeSpan>();
            var said = new List<int>();
            var r = Updater.StartAgainIfBlocked(() => ++tries < 3 ? throw Recusa() : "arrancou", Updater.BlockedWaits, slept.Add, (n, _) => said.Add(n));
            return r == "arrancou" && tries == 3 && slept.SequenceEqual(Updater.BlockedWaits.Take(2)) && said.SequenceEqual(new[] { 1, 2 });
        });
        Case("Nova tentativa: recusado sempre, dá o erro do Windows depois de todas as tentativas (o Install repõe a versão de antes)", () =>
        {
            var tries = 0;
            try { Updater.StartAgainIfBlocked<string>(() => { tries++; throw Recusa(); }, Updater.BlockedWaits, _ => { }); return false; }
            catch (Win32Exception e) { return e.NativeErrorCode == 4551 && tries == Updater.BlockedWaits.Length + 1 && Updater.BlockedByWindows(e); }
        });
        Case("Nova tentativa: outro erro (acesso negado, ficheiro em falta) não espera nem tenta outra vez", () =>
        {
            foreach (var code in new[] { 5, 2 })
            {
                var tries = 0;
                var slept = 0;
                try { Updater.StartAgainIfBlocked<string>(() => { tries++; throw new Win32Exception(code); }, Updater.BlockedWaits, _ => slept++); return false; }
                catch (Win32Exception e) { if (e.NativeErrorCode != code || tries != 1 || slept != 0) return false; }
            }
            return true;
        });
        Case("Nova tentativa: também com os erros de reputação mais novos (4580 a 4582, um deles diz para tentar mais tarde)", () =>
            new[] { 4580, 4581, 4582 }.All(c => Updater.BlockedByWindows(Recusa(c)) && Updater.WindowsBlockCode(new InvalidOperationException("x", Recusa(c))) == c));
        Case("Nova tentativa: as esperas somam menos de um minuto (o Update não fica preso) e a primeira dá tempo à nuvem", () =>
            Updater.BlockedWaits.Length >= 2 && Updater.BlockedWaits[0] >= TimeSpan.FromSeconds(1)
            && Updater.BlockedWaits.Aggregate(TimeSpan.Zero, (a, b) => a + b) < TimeSpan.FromMinutes(1));
        // As tentativas fazem-se antes de mudar o nome a seja o que for (SondaArranqueTests.cs prova a ordem com ficheiros)
        Case("Nova tentativa: o Install pergunta ao Windows com as esperas certas e diz que ele ainda verifica", () =>
        {
            var install = Between(Src("Core", "Updater.cs"), "public static void Install(", "public static void InstallAt(");
            return install.Contains("StartProbe.Ask(f)") && install.Contains("Waits: BlockedWaits") && install.Contains("Sleep: Thread.Sleep")
                && install.Contains("Windows is still checking the new version…") && install.Contains("status?.Invoke(");
        });
        Case("Nova tentativa: a linha de progresso do Update mostra o que o Install diz enquanto tenta outra vez", () =>
            Src("Views", "MainWindow.Update.cs").Contains("Updater.Install(sha, () => Dispatcher.Invoke(PrepareExitForUpdate), state, t => Dispatcher.Invoke(() => ProgressText.Text = t))"));

        // ---- Recusado e sem conseguir voltar atrás: nunca "nada mudou"
        Case("Rollback: com o .old livre, a versão de antes volta ao nome de sempre e o exe novo fica de lado", () =>
        {
            var dir = Directory.CreateTempSubdirectory("rollback-").FullName;
            try
            {
                string exe = Path.Combine(dir, "app.exe"), neu = Path.Combine(dir, "app.new.exe"), old = exe + ".old";
                File.WriteAllText(exe, "nova"); File.WriteAllText(old, "velha");
                return Updater.Rollback(exe, neu, old) && File.ReadAllText(exe) == "velha" && File.ReadAllText(neu) == "nova" && !File.Exists(old);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });
        Case("Rollback: com o .old preso (um antivírus), diz que falhou: não fica exe no nome de sempre", () =>
        {
            var dir = Directory.CreateTempSubdirectory("rollback-").FullName;
            try
            {
                string exe = Path.Combine(dir, "app.exe"), neu = Path.Combine(dir, "app.new.exe"), old = exe + ".old";
                File.WriteAllText(exe, "nova"); File.WriteAllText(old, "velha");
                bool ok;
                using (new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.None)) ok = Updater.Rollback(exe, neu, old);
                return !ok && !File.Exists(exe) && File.Exists(old);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });
        Case("Rollback: o Install lança o erro próprio só quando o rollback falha, com o erro do Windows dentro", () =>
        {
            var dir = Directory.CreateTempSubdirectory("rollback-").FullName;
            FileStream? preso = null;
            try
            {
                string exe = Path.Combine(dir, "app.exe"), neu = Path.Combine(dir, "app.new.exe"), old = exe + ".old";
                File.WriteAllText(exe, "velha"); File.WriteAllText(neu, "nova");
                var passos = new Updater.InstallSteps(_ => 0, Updater.BlockedWaits, _ => { }, (_, _) => { },
                    () => { preso = new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.None); throw Recusa(); }, (_, _) => true);
                try { Updater.InstallAt(exe, neu, old, Updater.Sha256Of(neu), passos); return false; }
                catch (Updater.RollbackFailedException e) { return e.Exe == exe && e.OldExe == old && e.InnerException is Win32Exception { NativeErrorCode: 4551 }; }
            }
            finally { preso?.Dispose(); try { Directory.Delete(dir, true); } catch { } }
        });
        Case("Rollback: o Update trata-o antes da recusa do Windows e o aviso diz como resolver, sem dizer que nada mudou", () =>
        {
            var click = Between(Src("Views", "MainWindow.Update.cs"), "async void Update_Click(", "public static string RollbackFailedSays(");
            var t = MainWindow.RollbackFailedSays(@"C:\Program Files\Pickroute\Pickroute.exe.old", @"C:\Program Files\Pickroute\Pickroute.exe");
            var lost = click.IndexOf("if (ex is Updater.RollbackFailedException lost)", StringComparison.Ordinal);
            return lost > 0 && lost < click.IndexOf("if (Updater.BlockedByWindows(ex))", StringComparison.Ordinal)
                && t.Contains("Pickroute.exe.old") && t.Contains("install it again") && !t.Contains("Nothing changed", StringComparison.OrdinalIgnoreCase)
                && !Updater.BlockedSays("1.2.1").Equals(t);
        });
    }
}
