#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// As linhas do Log de uma cópia de configs interrompida levam nomes de contas: o relatório tapa-os, mesmo de uma conta que já mudou de nome.
// E o que fica guardado para tentar instalar mais tarde não entra numa instalação nova vindo da pasta de onde se instalou.
static class NomesNoRelatorioTests
{
    public static void Run(Action<string, bool, string> check)
    {
        var nomes = new[] { "Zé da Esquina", "maria, a 2.ª", "Conta (velha)", "it", "K1tten and 3", "sexta", "setima", "oitava" };
        CfgWait Espera(int n, bool origem) => new(Enumerable.Range(0, n).Select(i => i.ToString()).ToArray(), origem);
        string Nome(string id) => nomes[int.Parse(id)];
        var linhas = new List<(string Caso, string Linha, string Fica)>();
        foreach (var modo in new[] { CfgMode.Main, CfgMode.Previous })
            linhas.Add(($"origem cortada, {modo}", MainWindow.CfgWaitLogLine("CS2 closed", modo, Espera(1, true), Nome), "was cut short, so it has only part of it."));
        linhas.Add(("uma conta mudou depois", MainWindow.CfgWaitLogLine("Copy", CfgMode.Latest, Espera(1, false), Nome), " changed in CS2 after a copy to it was cut short."));
        linhas.Add(("três contas mudaram depois", MainWindow.CfgWaitLogLine("Copy", CfgMode.Latest, Espera(3, false), Nome), " changed in CS2 after a copy to them was cut short."));
        linhas.Add(("oito contas mudaram depois", MainWindow.CfgWaitLogLine("Copy", CfgMode.Latest, Espera(8, false), Nome), " and 3 more changed in CS2 after a copy to them was cut short."));
        linhas.Add(("a origem de uma cópia pedida", MainWindow.CfgHalfLogLine(nomes[0]), " had been cut short, so its config can be part of that copy"));
        foreach (var (caso, linha, fica) in linhas)
        {
            var log = $"2026-12-27 10:00:00 [Info] Pickroute started.\r\n2026-12-27 10:00:01 [Warn] {linha}\r\n2026-12-27 10:00:02 [Info] Nothing to hide here.\r\n";
            var saida = Report.HideNames(log);
            var visto = nomes.Where(n => n != "it" && linha.Contains(n) && saida.Contains(n)).ToArray();
            check($"Relatório, cópia cortada ({caso}): o nome sai tapado e o resto da linha fica", linha.Contains(nomes[0]) && visto.Length == 0 && saida.Contains("(hidden)") && saida.Contains(fica)
                && saida.Contains("Pickroute started.\r\n") && saida.EndsWith("[Info] Nothing to hide here.\r\n"), saida.Trim());
        }

        var dir = Directory.CreateTempSubdirectory("retry-").FullName;
        try
        {
            var (de, para) = (Path.Combine(dir, "de"), Path.Combine(dir, "para"));
            Directory.CreateDirectory(de);
            File.WriteAllText(Path.Combine(de, "accounts.json"), "[]");
            File.WriteAllText(Path.Combine(de, AppIds.Files.UpdateRetry), "{\"Version\":\"9.9.9\"}");
            Installer.CopyData(de, para);
            check("Install: o que está à espera de ser instalado não vem da pasta de onde se instala", Installer.Skip("UPDATE-RETRY.json") && !File.Exists(Path.Combine(para, AppIds.Files.UpdateRetry)), "");
            check("Install: e os dados continuam a vir", File.Exists(Path.Combine(para, "accounts.json")), "");
        }
        catch (Exception ex) { check("Install: o que está à espera de ser instalado não vem da pasta de onde se instala", false, ex.Message); }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
