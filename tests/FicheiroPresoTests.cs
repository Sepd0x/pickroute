#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using SRT;
using SRT.Core;

// Um antivírus a ler o exe novo não deixa mudar-lhe o nome durante uns instantes: o update falhava à primeira. Agora insiste uns segundos.
static class FicheiroPresoTests
{
    public static void Run(Action<string, bool, string> check)
    {
        void C(string nome, Func<string, (bool Ok, string Detalhe)> corre)
        {
            var dir = Directory.CreateTempSubdirectory("preso-").FullName;
            try { var (ok, d) = corre(dir); check("Ficheiro preso: " + nome, ok, d); }
            catch (Exception ex) { check("Ficheiro preso: " + nome, false, ex.GetType().Name + ": " + ex.Message); }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }
        // Como um antivírus a ler: os outros podem ler, ninguém muda o nome
        FileStream Prende(string f) => new(f, FileMode.Open, FileAccess.Read, FileShare.Read);
        (string Exe, string Novo, string Velho) Cena(string dir)
        {
            var c = (Exe: Path.Combine(dir, "app.exe"), Novo: Path.Combine(dir, "app.new.exe"), Velho: Path.Combine(dir, "app.exe.old"));
            File.WriteAllText(c.Exe, "velha"); File.WriteAllText(c.Novo, "nova");
            return c;
        }

        foreach (var qual in new[] { "novo", "que corre" })
            C($"o exe {qual} preso por um bocado: a troca espera e faz-se", dir =>
            {
                var c = Cena(dir);
                var preso = Prende(qual == "novo" ? c.Novo : c.Exe);
                var larga = Task.Run(async () => { await Task.Delay(600); preso.Dispose(); });
                Updater.Swap(c.Exe, c.Novo, c.Velho, (_, _) => true);
                larga.Wait();
                return (File.ReadAllText(c.Exe) == "nova" && File.ReadAllText(c.Velho) == "velha" && !File.Exists(c.Novo), "");
            });
        C("o download acabado e preso toma o nome quando o largam, por cima de um que lá estivesse", dir =>
        {
            var c = Cena(dir);
            File.WriteAllText(c.Novo + ".part", "acabada");
            var preso = Prende(c.Novo + ".part");
            var esperas = 0;
            Updater.Rename(c.Novo + ".part", c.Novo, true, _ => { if (++esperas == 3) preso.Dispose(); });
            return (esperas == 3 && File.ReadAllText(c.Novo) == "acabada" && !File.Exists(c.Novo + ".part"), esperas.ToString());
        });
        C("preso sem largar: desiste ao fim de uns segundos e volta à versão antiga", dir =>
        {
            var c = Cena(dir);
            using var preso = Prende(c.Novo);
            Exception? erro = null;
            try { Updater.Swap(c.Exe, c.Novo, c.Velho, (_, _) => true); } catch (Exception ex) { erro = ex; }
            return (erro is IOException && UpdateFailure.WindowsCode(erro) == 32 && File.ReadAllText(c.Exe) == "velha" && !File.Exists(c.Velho) && File.Exists(c.Novo), erro?.Message ?? "nenhum erro");
        });
        // Quanto tempo a pasta esteve sem exe no nome de sempre: os atalhos e o arranque com o Windows não abriam nada
        (TimeSpan SemExe, Exception? Erro) Vigia(string exe, Action troca)
        {
            var (fim, pior, desde) = (false, TimeSpan.Zero, (long?)null);
            var vigia = new Thread(() =>
            {
                while (!Volatile.Read(ref fim))
                {
                    if (File.Exists(exe)) desde = null;
                    else { desde ??= Stopwatch.GetTimestamp(); var ha = Stopwatch.GetElapsedTime(desde.Value); if (ha > pior) pior = ha; }
                    Thread.Sleep(5);
                }
            });
            vigia.Start();
            Exception? erro = null;
            try { troca(); } catch (Exception ex) { erro = ex; }
            Volatile.Write(ref fim, true);
            vigia.Join();
            return (pior, erro);
        }
        C("com o exe novo preso, a app antiga fica no nome dela enquanto se espera", dir =>
        {
            var c = Cena(dir);
            var preso = Prende(c.Novo);
            var larga = Task.Run(async () => { await Task.Delay(1500); preso.Dispose(); });
            var (sem, erro) = Vigia(c.Exe, () => Updater.Swap(c.Exe, c.Novo, c.Velho, (_, _) => true));
            larga.Wait();
            return (erro == null && File.ReadAllText(c.Exe) == "nova" && sem < TimeSpan.FromMilliseconds(500), $"sem exe {sem.TotalMilliseconds:0} ms");
        });
        C("agarrado mesmo a meio da troca: a app antiga volta ao nome dela em menos de 3 s", dir =>
        {
            var c = Cena(dir);
            FileStream? preso = null;
            var (sem, erro) = Vigia(c.Exe, () => Updater.Swap(c.Exe, c.Novo, c.Velho, (_, _) => { preso = Prende(c.Novo); return true; }));
            preso?.Dispose();
            return (UpdateFailure.WindowsCode(erro) == 32 && File.ReadAllText(c.Exe) == "velha" && File.ReadAllText(c.Novo) == "nova" && sem < TimeSpan.FromSeconds(3), $"sem exe {sem.TotalMilliseconds:0} ms, {erro?.Message}");
        });
        C("preso sem largar: nem se chega a tirar a app antiga do nome dela, nem a pedir nada ao Windows", dir =>
        {
            var c = Cena(dir);
            using var preso = Prende(c.Novo);
            var pedidos = 0;
            var (sem, erro) = Vigia(c.Exe, () => Updater.Swap(c.Exe, c.Novo, c.Velho, (_, _) => { pedidos++; return true; }));
            return (UpdateFailure.WindowsCode(erro) == 32 && pedidos == 0 && sem == TimeSpan.Zero && File.ReadAllText(c.Exe) == "velha", $"pedidos={pedidos}, sem exe {sem.TotalMilliseconds:0} ms");
        });
        // O Windows começa a encerrar enquanto se espera pelo antivírus
        C("com o Windows a encerrar durante a espera, nada muda de nome e a versão nova não arranca", dir =>
        {
            var c = Cena(dir);
            var (arrancou, pedidos, aSair) = (0, 0, false);
            FileStream? preso = null;
            Task? larga = null;
            // Aceite pelo Windows; o antivírus agarra-se ao exe novo e, antes de o largar, o Windows começa a encerrar
            bool Segue() { preso = Prende(c.Novo); larga = Task.Run(async () => { await Task.Delay(400); Volatile.Write(ref aSair, true); preso.Dispose(); }); return true; }
            var (sem, erro) = Vigia(c.Exe, () => Updater.InstallAt(c.Exe, c.Novo, c.Velho, Updater.Sha256Of(c.Novo),
                new(_ => 0, [], _ => { }, (_, _) => { }, () => arrancou++, (_, _) => { pedidos++; return true; }, GoOn: Segue, Leaving: () => Volatile.Read(ref aSair))));
            larga?.Wait();
            return (erro == null && arrancou == 0 && pedidos == 0 && sem == TimeSpan.Zero && File.ReadAllText(c.Exe) == "velha" && File.ReadAllText(c.Novo) == "nova" && !File.Exists(c.Velho), $"arranques={arrancou} pedidos={pedidos} {erro?.Message}");
        });
        C("no total espera menos de 10 s", _ => (Updater.HeldWaits.Sum(w => w.TotalSeconds) is > 3 and < 10, ""));
        C("um erro que não é de ficheiro preso falha logo, sem esperar", dir =>
        {
            var c = Cena(dir);
            var esperas = 0;
            string Erro(string de, string para) { try { Updater.Rename(de, para, false, _ => esperas++); return "nenhum"; } catch (Exception ex) { return ex.GetType().Name; } }
            var falta = Erro(Path.Combine(dir, "nada.exe"), c.Velho);
            var ocupado = Erro(c.Novo, c.Exe);                      // já existe e não se substitui
            Directory.CreateDirectory(c.Velho);
            var pasta = Erro(c.Novo, c.Velho);                      // há uma pasta com esse nome
            return (falta == nameof(FileNotFoundException) && ocupado != "nenhum" && pasta != "nenhum" && esperas == 0, $"{falta} {ocupado} {pasta} esperas={esperas}");
        });
        C("o exe novo que não arrancou e está preso: a versão antiga volta na mesma ao nome de sempre", dir =>
        {
            var c = Cena(dir);
            FileStream? preso = null;
            Task? larga = null;
            // O antivírus agarra-se ao exe novo quando ele tenta arrancar, e o Windows recusa-o
            void Arranca()
            {
                preso = new FileStream(c.Exe, FileMode.Open, FileAccess.Read, FileShare.Read);
                larga = Task.Run(async () => { await Task.Delay(600); preso.Dispose(); });
                throw new Win32Exception(4551);
            }
            Exception? erro = null;
            try { Updater.InstallAt(c.Exe, c.Novo, c.Velho, Updater.Sha256Of(c.Novo), new(_ => 0, [], _ => { }, (_, _) => { }, Arranca, (_, _) => true)); }
            catch (Exception ex) { erro = ex; }
            larga?.Wait();
            return (erro is Win32Exception { NativeErrorCode: 4551 } && File.ReadAllText(c.Exe) == "velha" && File.ReadAllText(c.Novo) == "nova", $"{erro?.GetType().Name} {File.ReadAllText(c.Exe)}");
        });
        // Um programa que prende os dois ficheiros mais tempo do que a app espera: a app não pode dizer que ficou tudo como estava
        C("o novo e o antigo presos a meio da troca: diz que não há app no nome de sempre", dir =>
        {
            var c = Cena(dir);
            FileStream? novo = null, velho = null;
            var fim = false;
            // Agarra o antigo assim que ele aparece com o nome .old
            var agarra = new Thread(() => { while (!Volatile.Read(ref fim) && velho == null) { try { velho = Prende(c.Velho); } catch { Thread.Sleep(1); } } });
            Exception? erro = null;
            try { Updater.Swap(c.Exe, c.Novo, c.Velho, (_, _) => { novo = Prende(c.Novo); agarra.Start(); return true; }); } catch (Exception ex) { erro = ex; }
            Volatile.Write(ref fim, true);
            agarra.Join();
            var semExe = !File.Exists(c.Exe);
            novo?.Dispose(); velho?.Dispose();
            var diz = erro == null ? "" : MainWindow.UpdateFailureSays(erro, "1.2.6");
            return (semExe && erro is Updater.RollbackFailedException { NewInPlace: false } lost && lost.OldExe == c.Velho && UpdateFailure.WindowsCode(lost.InnerException) == 32 && UpdateFailure.Of(erro) == UpdateFailKind.RollbackFailed
                && diz.Contains("app.exe.old") && !diz.Contains("keeps working"), $"semExe={semExe} {erro?.GetType().Name}: {diz}");
        });
        C("recusada pelo Windows e presa no lugar da app: não diz que a versão antiga está lá", dir =>
        {
            var c = Cena(dir);
            FileStream? preso = null;
            void Arranca() { preso = Prende(c.Exe); throw new Win32Exception(4551); }
            Exception? erro = null;
            try { Updater.InstallAt(c.Exe, c.Novo, c.Velho, Updater.Sha256Of(c.Novo), new(_ => 0, [], _ => { }, (_, _) => { }, Arranca, (_, _) => true)); }
            catch (Exception ex) { erro = ex; }
            var (noLugar, guardada) = (File.ReadAllText(c.Exe), File.Exists(c.Velho) ? File.ReadAllText(c.Velho) : "");
            preso?.Dispose();
            var diz = erro == null ? "" : MainWindow.UpdateFailureSays(erro, "1.2.6", later: true, next: "1.2.7");
            return (noLugar == "nova" && guardada == "velha" && erro is Updater.RollbackFailedException { NewInPlace: true, InnerException: Win32Exception { NativeErrorCode: 4551 } }
                && diz.Contains("delete app.exe and rename ") && diz.Contains("app.exe.old to app.exe") && !diz.Contains("still on") && !diz.Contains("keeps working"), $"{noLugar} {guardada} {erro?.GetType().Name}: {diz}");
        });
    }
}
