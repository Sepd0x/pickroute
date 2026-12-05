using System.IO;
using SRT;
using SRT.Core;

// O plafond de dados móveis: aviso a 80 % e quando acaba, uma vez cada por mês, nunca com o CS2 aberto, com o relógio da app.
static class PlafondTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 15, 20, 0, 0);
        const string m = "2026-12";
        DataWarning Due(long bytes, double gb, string near = null, string over = null, bool cs2 = false, string month = m) =>
            DataMeter.Due(bytes, gb, month, near, over, now, cs2);

        // ---------------- 80 % e 100 %
        check("Plafond: abaixo de 80 % não avisa", Due(7_999_999_999, 10) == DataWarning.None, Due(7_999_999_999, 10).ToString());
        check("Plafond: a 80 % avisa que está perto", Due(8_000_000_000, 10) == DataWarning.Near, Due(8_000_000_000, 10).ToString());
        check("Plafond: o de 80 % só uma vez no mês", Due(9_000_000_000, 10, near: m) == DataWarning.None, "");
        check("Plafond: a 100 % avisa que acabou, mesmo depois do de 80 %", Due(10_000_000_000, 10, near: m) == DataWarning.Over, "");
        check("Plafond: o de 100 % só uma vez no mês", Due(12_000_000_000, 10, near: m, over: m) == DataWarning.None, "");
        check("Plafond: a passar logo dos 100 % só vem o de 100 %", Due(11_000_000_000, 10) == DataWarning.Over, "");
        check("Plafond: depois do de 100 %, baixar não traz o de 80 %", Due(8_500_000_000, 10, over: m) == DataWarning.None, "");
        check("Plafond: um aviso do mês passado não conta neste", Due(8_000_000_000, 10, near: "2026-11") == DataWarning.Near
            && Due(10_000_000_000, 10, near: "2026-11", over: "2026-11") == DataWarning.Over, "");
        check("Plafond: um plano posto abaixo do já gasto avisa logo", Due(5_000_000_000, 3) == DataWarning.Over, "");
        check("Plafond: com 0 (desligado) não avisa", Due(50_000_000_000, 0) == DataWarning.None, "");

        // ---------------- Nunca a meio de uma partida, e nunca com os bytes de outro mês
        check("Plafond: com o CS2 aberto o aviso espera", Due(8_000_000_000, 10, cs2: true) == DataWarning.None
            && Due(10_000_000_000, 10, cs2: true) == DataWarning.None, "");
        check("Plafond: o CS2 fecha e o aviso guardado vem", Due(10_000_000_000, 10, cs2: false) == DataWarning.Over, "");
        check("Plafond: bytes do mês passado não avisam no início deste", Due(10_000_000_000, 10, month: "2026-11") == DataWarning.None
            && Due(10_000_000_000, 10, month: null) == DataWarning.None, "");
        check("Plafond: o mês segue o relógio dado (AppClock nos testes)",
            DataMeter.Due(8_000_000_000, 10, "2027-01", null, null, new DateTime(2027, 1, 1, 0, 5, 0), false) == DataWarning.Near
            && DataMeter.Due(8_000_000_000, 10, "2026-12", null, null, new DateTime(2027, 1, 1, 0, 5, 0), false) == DataWarning.None, "");

        // ---------------- Os textos
        var near = MainWindow.DataWarnText(DataWarning.Near, 8_100_000_000, 10, false);
        var over = MainWindow.DataWarnText(DataWarning.Over, 10_200_000_000, 10, false);
        check("Plafond: o texto dos 80 %", near == "8.10 GB of mobile data used through the phone this month: 80 % of your 10 GB plan (Connection > Page settings > Mobile data).", near);
        check("Plafond: o texto dos 100 %", over == "10.20 GB of mobile data used through the phone this month: your 10 GB plan is used up (Connection > Page settings > Mobile data).", over);
        var whole = MainWindow.DataWarnText(DataWarning.Over, 10_200_000_000, 10, true);
        check("Plafond: no Whole PC diz que o Game only tira o resto do PC do telemóvel",
            whole == over + " In Whole PC, Windows updates and downloads use it too: Game only keeps them on your home connection.", whole);
        check("Plafond: plano com casa decimal", MainWindow.DataWarnText(DataWarning.Near, 1_250_000_000, 1.5, false).Contains("your 1.5 GB plan"), "");

        // ---------------- Na janela: o relógio da app, cada tick, e o mês guardado
        var tray = Src("Views", "MainWindow.Tray.cs");
        var count = tray[tray.IndexOf("void CountData()", StringComparison.Ordinal)..tray.IndexOf("void WarnData(", StringComparison.Ordinal)];
        check("Plafond: o CountData usa o AppClock e não o DateTime.Now", count.Contains("var now = AppClock.Now;") && !count.Contains("DateTime.Now"), "");
        check("Plafond: o aviso vê-se em cada tick, não só quando entram dados", count.Contains("        }\n        WarnData(now);\n        ShowData();\n    }"), "");
        check("Plafond: o aviso passa o CS2 aberto ao Due", tray.Contains("now, Steam.Cs2Running)"), "");
        check("Plafond: o de 100 % marca também o de 80 %", tray.Contains("if (due == DataWarning.Over) _s.DataWarnedMonth = _s.DataMonth;\n        _s.DataNearMonth = _s.DataMonth;"), "");
        check("Plafond: o mês do aviso de 80 % não vai na cópia das definições", SettingsBackup.SettingsLeftOut.Contains("DataNearMonth"), "");

        // ---------------- A caixa diz que é o plano do mês e que avisa a 80 % e 100 %
        var xaml = Src("MainWindow.xaml");
        check("Plafond: a caixa chama-se Monthly data plan", xaml.Contains("<TextBlock Text=\"Monthly data plan\"/>") && !xaml.Contains("<TextBlock Text=\"Warn me after\"/>"), "");
        check("Plafond: a dica diz 80 % e 100 % e que espera pelo CS2",
            xaml.Contains("warns at 80 % and again when it is used up, once each a month. While CS2 is open the warning waits until it closes."), "");

        // ---------------- A ligação limitada do Windows ficou de fora (sem via suportada para a escrever): nada no registo nem no broker
        var all = string.Join("\n", Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "Privado" + Path.DirectorySeparatorChar)).Select(File.ReadAllText));
        check("Plafond: a app não escreve o custo da ligação no Windows", !all.Contains("DusmSvc") && !all.Contains("DefaultMediaCost") && !all.Contains("UserCost"), "");
    }
}
