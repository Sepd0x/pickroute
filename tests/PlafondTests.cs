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

        // ---------------- O dia em que o plano renova
        var d = (int y, int mo, int day) => new DateTime(y, mo, day, 12, 0, 0);
        check("Renovação: o dia 1 é o mês do calendário, como antes", DataMeter.Month(d(2026, 12, 3)) == "2026-12" && DataMeter.Month(d(2026, 12, 3), 1) == "2026-12"
            && DataMeter.Start(d(2026, 12, 3)) == new DateTime(2026, 12, 1), "");
        check("Renovação: dia 15, antes do dia 15 ainda é o mês que começou a 15 do mês passado",
            DataMeter.Month(d(2026, 12, 14), 15) == "2026-11" && DataMeter.Month(d(2026, 12, 15), 15) == "2026-12" && DataMeter.Start(d(2026, 12, 3), 15) == new DateTime(2026, 11, 15), "");
        check("Renovação: dia 31 num mês mais curto é o último dia", DataMeter.Start(d(2027, 2, 28), 31) == new DateTime(2027, 2, 28)
            && DataMeter.Start(d(2027, 2, 27), 31) == new DateTime(2027, 1, 31) && DataMeter.Start(d(2026, 11, 30), 31) == new DateTime(2026, 11, 30), "");
        check("Renovação: janeiro antes do dia volta a dezembro do ano anterior", DataMeter.Month(d(2027, 1, 5), 20) == "2026-12", "");
        check("Renovação: dias fora de 1 a 31 contam como o mais perto", DataMeter.Start(d(2026, 12, 3), 0) == new DateTime(2026, 12, 1)
            && DataMeter.Start(d(2026, 12, 31), 99) == new DateTime(2026, 12, 31), "");
        check("Renovação: a contagem continua até ao dia e recomeça nele",
            DataMeter.AddToMonth("2026-11", 5, 1, d(2026, 12, 14), 15) == ("2026-11", 6L) && DataMeter.AddToMonth("2026-11", 5, 1, d(2026, 12, 15), 15) == ("2026-12", 1L), "");
        check("Renovação: os avisos seguem o mês do plano", DataMeter.Due(8_000_000_000, 10, "2026-11", null, null, d(2026, 12, 10), false, 15) == DataWarning.Near
            && DataMeter.Due(8_000_000_000, 10, "2026-11", null, null, d(2026, 12, 16), false, 15) == DataWarning.None, "");
        check("Renovação: a caixa aceita 1 a 31, o resto é 1", MainWindow.DataResetDayOf("15") == 15 && MainWindow.DataResetDayOf(" 31 ") == 31
            && MainWindow.DataResetDayOf("0") == 1 && MainWindow.DataResetDayOf("32") == 1 && MainWindow.DataResetDayOf("abc") == 1 && MainWindow.DataResetDayOf(null) == 1, "");
        var moved = MainWindow.DataRenewMoved("2026-12", 7, "2026-12", "2026-12", 1, 15, d(2026, 12, 3));
        check("Renovação: mudar o dia leva a contagem e os avisos para o mês novo (não recomeça do zero nem avisa outra vez)",
            moved == ("2026-11", 7L, "2026-11", "2026-11"), moved.ToString());
        check("Renovação: meses antigos ficam como estão", MainWindow.DataRenewMoved("2026-10", 7, "2026-09", null, 1, 15, d(2026, 12, 3)) == ("2026-10", 7L, "2026-09", null), "");
        var since = MainWindow.DataText(85_400_000, 1_240_000_000, d(2026, 12, 3), 15);
        check("Renovação: a linha do Phone diz desde quando", since == "Mobile data: 85 MB since the app opened, 1.24 GB since November 15.", since);
        check("Renovação: dia com um algarismo sem zero à frente", MainWindow.DayName(new DateTime(2026, 11, 5)) == "November 5", MainWindow.DayName(new DateTime(2026, 11, 5)));
        check("Renovação: com o dia 1 a linha fica igual", MainWindow.DataText(85_400_000, 1_240_000_000, d(2026, 11, 20)) == MainWindow.DataText(85_400_000, 1_240_000_000, d(2026, 11, 20), 1)
            && MainWindow.DataText(85_400_000, 1_240_000_000, d(2026, 11, 20), 1).EndsWith(" in November."), "");
        var trayAll = Src("Views", "MainWindow.Tray.cs");
        check("Renovação: o contador, o aviso e a linha usam o dia guardado", trayAll.Contains("added, now, _s.DataResetDay);")
            && trayAll.Contains("Steam.Cs2Running, _s.DataResetDay);") && trayAll.Contains("DataMeter.Month(now, _s.DataResetDay)") && trayAll.Contains("DataText(_data.Session, month, now, _s.DataResetDay)"), "");
        check("Renovação: a caixa enche-se com o dia guardado", Src("Views", "MainWindow.Settings.cs").Contains("DataResetBox.Text = _s.DataResetDay.ToString("), "");
        check("Renovação: de origem é o dia 1", new Settings().DataResetDay == 1, "");

        // ---------------- Os textos
        var near = MainWindow.DataWarnText(DataWarning.Near, 8_100_000_000, 10, false);
        var over = MainWindow.DataWarnText(DataWarning.Over, 10_200_000_000, 10, false);
        check("Plafond: o texto dos 80 % (um nome só para o ajuste: monthly plan; uma casa decimal; a parte gasta)", near == "Mobile data: 8.1 of 10 GB of your monthly plan used on this PC (81%).", near);
        check("Plafond: o texto dos 100 % começa pelo título", over == "Configured mobile data limit reached. Mobile data: 10.2 of 10 GB of your monthly plan used on this PC (102%).", over);
        check("Plafond: os 80 % certos não descem para 79 % por arredondamento", MainWindow.DataWarnText(DataWarning.Near, 8_000_000_000, 10, false).EndsWith("(80%)."), MainWindow.DataWarnText(DataWarning.Near, 8_000_000_000, 10, false));
        var whole = MainWindow.DataWarnText(DataWarning.Over, 10_200_000_000, 10, true);
        check("Plafond: no Whole PC diz que o Game only tira o resto do PC do telemóvel",
            whole == over + " Whole PC also uses mobile data for Windows updates and downloads. Switch to Game only to save data.", whole);
        check("Plafond: plano com casa decimal e gasto abaixo de 1 GB", MainWindow.DataWarnText(DataWarning.Near, 1_240_000_000, 1.5, false).Contains(" 1.2 of 1.5 GB ")
            && MainWindow.DataWarnText(DataWarning.Near, 420_000_000, 0.5, false).Contains(" 0.4 of 0.5 GB "), MainWindow.DataWarnText(DataWarning.Near, 420_000_000, 0.5, false));
        check("Plafond: o texto nunca diz quanto resta na operadora (só o que este PC gastou)",
            new[] { near, over, whole }.All(t => t.Contains("on this PC") && !t.Contains("left") && !t.Contains("remaining")), "");

        // ---------------- Na janela: o relógio da app, cada tick, e o mês guardado
        var tray = Src("Views", "MainWindow.Tray.cs");
        var count = tray[tray.IndexOf("void CountData()", StringComparison.Ordinal)..tray.IndexOf("void WarnData(", StringComparison.Ordinal)];
        check("Plafond: o CountData usa o AppClock e não o DateTime.Now", count.Contains("var now = AppClock.Now;") && !count.Contains("DateTime.Now"), "");
        check("Plafond: o aviso vê-se em cada tick, não só quando entram dados", count.Contains("        }\n        WarnData(now);\n        ShowData();\n    }"), "");
        check("Plafond: o aviso passa o CS2 aberto ao Due", tray.Contains("now, Steam.Cs2Running, _s.DataResetDay)"), "");
        check("Plafond: o de 100 % marca também o de 80 %", tray.Contains("if (due == DataWarning.Over) _s.DataWarnedMonth = _s.DataMonth;\n        _s.DataNearMonth = _s.DataMonth;"), "");
        check("Plafond: o mês do aviso de 80 % não vai na cópia das definições", SettingsBackup.SettingsLeftOut.Contains("DataNearMonth"), "");

        // ---------------- O aviso abre a caixa: o botão do toast e um clique na notificação do Windows
        var warn = tray[tray.IndexOf("void WarnData(", StringComparison.Ordinal)..tray.IndexOf("public static string DataWarnText(", StringComparison.Ordinal)];
        check("Plafond: o toast tem o botão Monthly data plan (o nome do ajuste), que abre a caixa; aos 100 % é vermelho", MainWindow.DataPlanAction == "Monthly data plan"
            && warn.Contains("due == DataWarning.Over ? Tone.Error : Tone.Warn, DataPlanAction, () => { OpenDataPlan(); return Task.CompletedTask; });")
            && warn.Contains("OpenPagePanel(\"net\");") && warn.Contains("DataWarnBox.BringIntoView()"), "");
        check("Plafond: o clique na notificação abre a caixa e é limpo logo a seguir",
            warn.Contains("_tray.NextBalloonClick = () => { ShowFromTray(); OpenDataPlan(); };")
            && warn.IndexOf("_tray.NextBalloonClick = null;", StringComparison.Ordinal) > warn.IndexOf("Toast(DataWarnText(", StringComparison.Ordinal), "");
        var icon = Src("Core", "Tray.cs");
        check("Bandeja: um clique na notificação faz o que ela pediu, senão abre a janela, e só uma vez",
            icon.Contains("NinBalloonUserClick = 0x405") && icon.Contains("var click = _balloonClick ?? _open;\n                _balloonClick = null;")
            && icon.Contains("_balloonClick = NextBalloonClick;") && icon.Contains("else if (mouse is NinBalloonTimeout or NinBalloonHide) _balloonClick = null;"), "");
        check("Bandeja: só o aviso de dados mexe no clique da notificação", !Src("Views", "MainWindow.Feedback.cs").Contains("NextBalloonClick"), "");

        // ---------------- A caixa diz que é o plano do mês e que avisa a 80 % e 100 %
        var xaml = Src("MainWindow.xaml");
        check("Plafond: a caixa chama-se Monthly data plan", xaml.Contains("<TextBlock Text=\"Monthly data plan\"/>") && !xaml.Contains("<TextBlock Text=\"Warn me after\"/>")
            && xaml.Contains("<TextBlock Text=\"GB per month · 0 = no warnings\" Style=\"{StaticResource OptSub}\"/>"), "");
        check("Plafond: a dica diz 80 % e 100 %, que conta só este PC e que espera pelo CS2",
            xaml.Contains("Counts data transferred through the phone's network adapter on this PC, not your total carrier usage. Warns once at 80% and again at 100% each month of your plan. Warnings are deferred until CS2 closes."), "");
        check("Renovação: a caixa Plan renews on day está logo a seguir ao plano", xaml.Contains("x:Name=\"DataResetBox\"") && xaml.Contains("LostFocus=\"DataReset_Changed\"")
            && xaml.IndexOf("<TextBlock Text=\"Plan renews on day\"/>", StringComparison.Ordinal) > xaml.IndexOf("<TextBlock Text=\"Monthly data plan\"/>", StringComparison.Ordinal)
            && xaml.Contains("<TextBlock Text=\"1 to 31 · the day your carrier's month starts\" Style=\"{StaticResource OptSub}\"/>"), "");

        // ---------------- A ligação limitada do Windows ficou de fora (sem via suportada para a escrever): nada no registo nem no broker.
        // Só Core/NewerLeftovers.cs lhe toca, para pôr de volta a marca que uma versão mais nova deixou (Correcoes123VoltarTests.cs)
        var all = string.Join("\n", Directory.GetFiles(Path.Combine(SecurityTests.Repo(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "Privado" + Path.DirectorySeparatorChar) && Path.GetFileName(f) != "NewerLeftovers.cs").Select(File.ReadAllText));
        check("Plafond: a app não escreve o custo da ligação no Windows", !all.Contains("DusmSvc") && !all.Contains("DefaultMediaCost") && !all.Contains("UserCost"), "");
    }
}
