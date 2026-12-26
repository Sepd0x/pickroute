#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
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
    }
}
