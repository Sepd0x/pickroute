using System.IO;
using SRT;
using SRT.Core;

// Funções das páginas que tinham de fazer o que dizem: a oferta de partilha depois de um ban vencido, o Network test com o teste sob
// carga a correr, o dia de renovação do plano de dados, as setas do sino, os avisos que reabrem a página, desfazer Achievements em
// parte e importar miras com a lista cheia. Um bloco por função.
static class FuncionamentoPaginasTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        OfertaPartilha(check);
        TesteSobCarga(check);
        DiaRenovacao(check);
        SetasSino(check);
        AvisosReabrem(check);
        DesfazerEmParte(check);
        MirasListaCheia(check);
    }

    static void MirasListaCheia(Action<string, bool, string> check)
    {
        // Lista cheia: importar diz que está cheia, nunca que "já estavam todas"
        var cheia = MainWindow.XhImportText(0, full: true);
        check("Miras: importar com a lista cheia diz que está cheia", cheia == $"The list is full ({CrosshairLibrary.MaxItems} crosshairs). Remove one first.", cheia);
        var algumas = MainWindow.XhImportText(3, full: true);
        check("Miras: importar algumas até encher diz quantas e que o resto não coube",
            algumas == $"Imported 3 crosshairs. The list is full ({CrosshairLibrary.MaxItems} crosshairs). Remove one first.", algumas);
        check("Miras: sem lista cheia, as mensagens de sempre", MainWindow.XhImportText(0, false) == "Every crosshair in that list is saved already."
            && MainWindow.XhImportText(1, false) == "Imported 1 crosshair." && MainWindow.XhImportText(4, false) == "Imported 4 crosshairs.", "");
        var xh = Src("Views", "MainWindow.Crosshairs.cs");
        check("Miras: a importação vê a lista cheia antes de juntar e usa estas mensagens",
            xh.Contains("if (XhLib.Items.Count >= CrosshairLibrary.MaxItems) { full = true; break; }") && xh.Contains("Toast(XhImportText(added, full), added > 0 && !full);"), "");
    }

    static void DesfazerEmParte(Action<string, bool, string> check)
    {
        // Desbloqueou A, B e C; ao desfazer, a Steam só voltou a bloquear A e C (B ficou: recusado)
        var h = new AchievementHistory();
        var e = h.Add(480, "S1", "Spacewar", "unlock-all",
            new List<AchievementState> { new() { Id = "A" }, new() { Id = "B" }, new() { Id = "C" } },
            new List<AchievementState> { new() { Id = "A", Achieved = true }, new() { Id = "B", Achieved = true }, new() { Id = "C", Achieved = true } }, DateTime.UtcNow)!;
        var depois = new List<AchievementState> { new() { Id = "A" }, new() { Id = "B", Achieved = true }, new() { Id = "C" } };
        var voltaram = h.MarkUndone(e, depois);
        check("Achievements: desfazer em parte não marca a entrada como desfeita", voltaram == 2 && !e.Undone, $"{voltaram} {e.Undone}");
        check("Achievements: fica na entrada só o que não voltou, e desfazer outra vez tenta só isso",
            e.Changes.Count == 1 && e.Changes[0].Id == "B" && AchievementHistory.Inverse(e) is [{ Id: "B", On: false }], string.Join(",", e.Changes.Select(c => c.Id)));
        // Da segunda vez a Steam aceita: agora sim, desfeita
        var tudo = h.MarkUndone(e, new List<AchievementState> { new() { Id = "A" }, new() { Id = "B" }, new() { Id = "C" } });
        check("Achievements: quando tudo voltou, a entrada fica desfeita", tudo == 1 && e.Undone && AchievementHistory.Inverse(e).Count == 0, "");
        check("History: a entrada desfeita continua a dizer o que a mudança fez", MainWindow.AchHistoryTitle(e) == "Unlock all: 3 unlocked" && e.Back.Count == 3,
            MainWindow.AchHistoryTitle(e));
        var umaSo = h.Add(346900, "S1", "AdVenture Capitalist", "set", new List<AchievementState> { new() { Id = "S" } },
            new List<AchievementState> { new() { Id = "S", Achieved = true } }, DateTime.UtcNow)!;
        h.MarkUndone(umaSo, new List<AchievementState> { new() { Id = "S" } });
        check("History: desfazer um Apply de uma conquista deixa \"Apply: 1 unlocked\", não só \"Apply:\"",
            umaSo.Undone && MainWindow.AchHistoryTitle(umaSo) == "Apply: 1 unlocked", MainWindow.AchHistoryTitle(umaSo));
        var pastaHistoria = Path.Combine(Path.GetTempPath(), "pickroute-historia-" + Guid.NewGuid().ToString("N"));
        var gravado = Path.Combine(pastaHistoria, AchievementHistory.FileName);
        try
        {
            Directory.CreateDirectory(pastaHistoria);
            h.Save(gravado);
            var lido = AchievementHistory.Load(gravado).Entries.Single(x => x.Id == umaSo.Id);
            check("History: o que já voltou fica guardado no ficheiro e a linha diz o mesmo depois de abrir outra vez",
                lido.Undone && lido.Changes.Count == 0 && lido.Back.Count == 1 && MainWindow.AchHistoryTitle(lido) == "Apply: 1 unlocked", MainWindow.AchHistoryTitle(lido));
        }
        finally { try { Directory.Delete(pastaHistoria, true); } catch { } }
        // Sem resposta da Steam (a lista não diz nada): nada conta como desfeito
        var e2 = h.Add(480, "S1", "Spacewar", "set", new List<AchievementState> { new() { Id = "X" } }, new List<AchievementState> { new() { Id = "X", Achieved = true } }, DateTime.UtcNow)!;
        check("Achievements: sem a lista de depois nada conta como desfeito", h.MarkUndone(e2, null) == 0 && !e2.Undone && e2.Changes.Count == 1, "");
        check("Achievements: o desfazer da página usa o que voltou mesmo",
            Src("Core", "Steam", "Local", "SteamGames.cs").Contains("history.MarkUndone(entry, items);")
            && Src("Views", "MainWindow.Achievements.cs").Contains("Toast(AchAppliedText(asked - left, left), left == 0);"), "");
    }

    static void AvisosReabrem(Action<string, bool, string> check)
    {
        // Um aviso dado em Crosshairs, Network test, Automations (ou outra página do registo) volta a abrir essa página a partir do sino
        var sem = PageRegistry.All.Where(p => p.Id != "Log" && NoticeCenter.PageOf(NoticeCenter.AreaOf(p.Id)) != p.Id).Select(p => p.Id).ToList();
        check("Avisos: cada página do registo (menos o Log) tem uma área que a reabre", sem.Count == 0, string.Join(", ", sem));
        check("Avisos: Crosshairs, Network test e Automations reabrem a sua página",
            new[] { "Crosshairs", "NetworkTest", "Automations" }.All(p => NoticeCenter.PageOf(NoticeCenter.AreaOf(p)) == p), "");
        // As áreas guardam-se como número no notices.json: as antigas mantêm o número
        check("Avisos: as áreas que já existiam mantêm o número", (int)NoticeArea.App == 0 && (int)NoticeArea.Settings == 7 && (int)NoticeArea.Update == 8
            && (int)NoticeArea.Drops == 9, "");
        check("Avisos: o Log e um número não dão área", NoticeCenter.AreaOf("Log") == NoticeArea.App && NoticeCenter.AreaOf("3") == NoticeArea.App, "");
        // A linha debaixo do aviso diz o nome da página como a barra lateral o mostra; uma área de uma versão mais nova diz a app
        var t = new DateTime(2026, 12, 4, 14, 2, 0);
        check("Avisos: o sítio é o nome da página", NoticeCenter.WhereText(new Notice { Area = NoticeArea.NetworkTest, At = t }, t) == "Network test · 14:02"
            && NoticeCenter.WhereText(new Notice { Area = NoticeArea.Cleanup, At = t }, t) == "Steam cleanup · 14:02"
            && NoticeCenter.WhereText(new Notice { Area = NoticeArea.Connection, At = t }, t) == "Connection · 14:02"
            && NoticeCenter.WhereText(new Notice { Area = (NoticeArea)99, At = t }, t) == "Pickroute · 14:02",
            NoticeCenter.WhereText(new Notice { Area = NoticeArea.NetworkTest, At = t }, t));
    }

    static void SetasSino(Action<string, bool, string> check)
    {
        // Só a linha do pedido de estrela (não é um botão): as setas não têm para onde ir e não lançam
        check("Sino: com só o pedido de estrela as setas não fazem nada", MainWindow.NoticeNextRow(0, -1, true) == -1 && MainWindow.NoticeNextRow(0, -1, false) == -1, "");
        check("Sino: sem linha com o teclado, a seta para baixo vai à primeira e para cima à última",
            MainWindow.NoticeNextRow(3, -1, true) == 0 && MainWindow.NoticeNextRow(3, -1, false) == 2, "");
        check("Sino: as setas param nas pontas", MainWindow.NoticeNextRow(3, 2, true) == 2 && MainWindow.NoticeNextRow(3, 0, false) == 0
            && MainWindow.NoticeNextRow(3, 1, true) == 2 && MainWindow.NoticeNextRow(3, 1, false) == 0, "");
        var notices = Src("Views", "MainWindow.Notices.cs");
        check("Sino: a tecla usa a regra e pára sem linha", notices.Contains("var next = NoticeNextRow(rows.Count, rows.FindIndex(r => r.IsKeyboardFocusWithin), e.Key == Key.Down);\n        if (next < 0) return;"), "");
    }

    static void DiaRenovacao(Action<string, bool, string> check)
    {
        var d = (int y, int mo, int day) => new DateTime(y, mo, day, 12, 0, 0);
        // 20 de dezembro, plano do dia 1 (9 GB contados desde 1 de dezembro), muda para o dia 18: o período novo começou a 18 e os 9 GB
        // são quase todos de antes. Com os dois meses chamados "2026-12" a contagem passava inteira para o período novo e avisava logo.
        var tarde = MainWindow.DataRenewMoved("2026-12", 9_000_000_000, "2026-12", "2026-12", 1, 18, d(2026, 12, 20));
        check("Plano de dados: um período novo que começou depois não leva o consumo do antigo", tarde == ("2026-12", 0L, null, null), tarde.ToString());
        check("Plano de dados: e os avisos do período novo ainda podem vir",
            DataMeter.Due(8_500_000_000, 10, tarde.Month, tarde.Near, tarde.Warned, d(2026, 12, 20), false, 18) == DataWarning.Near, "");
        // Do dia 10 para o dia 3, a 5 de dezembro: período antigo "2026-11" (10 nov.), novo "2026-12" (3 dez.): também recomeça
        var outro = MainWindow.DataRenewMoved("2026-11", 4_000_000_000, "2026-11", null, 10, 3, d(2026, 12, 5));
        check("Plano de dados: com nomes diferentes também recomeça do zero", outro == ("2026-12", 0L, null, null), outro.ToString());
        // O período novo começou antes (ou no mesmo dia): tudo o que se contou cabe nele e continua
        var cedo = MainWindow.DataRenewMoved("2026-12", 9_000_000_000, "2026-12", "2026-12", 18, 1, d(2026, 12, 20));
        check("Plano de dados: um período novo que começou antes continua a contagem e os avisos", cedo == ("2026-12", 9_000_000_000L, "2026-12", "2026-12"), cedo.ToString());
        var igual = MainWindow.DataRenewMoved("2026-11", 5, null, null, 31, 30, d(2026, 11, 30));
        check("Plano de dados: o mesmo dia de início fica igual", igual == ("2026-11", 5L, null, null), igual.ToString());
        check("Plano de dados: a página guarda também os bytes que a regra devolve",
            Src("Views", "MainWindow.Tray.cs").Contains("(_s.DataMonth, _s.DataMonthBytes, _s.DataWarnedMonth, _s.DataNearMonth) =\n            DataRenewMoved(_s.DataMonth, _s.DataMonthBytes,"), "");
    }

    static void TesteSobCarga(Action<string, bool, string> check)
    {
        // Run again durante o Test under load: não arranca (mediria a latência com a carga da própria app e guardava essa corrida)
        check("Network test: um teste de cada vez", MainWindow.NtCanRun(false, false) && !MainWindow.NtCanRun(true, false)
            && !MainWindow.NtCanRun(false, true) && !MainWindow.NtCanRun(true, true), "");
        var nt = Src("Views", "MainWindow.NetworkTest.cs");
        check("Network test: Run again e Run diagnosis desligados e recusados enquanto o teste sob carga corre",
            nt.Contains("NtEmptyRunBtn.IsEnabled = NtRunBtn.IsEnabled = NtCanRun(_ntRunning, _ntLoading);")
            && nt.Contains("async Task RunNetworkTest()\n    {\n        if (!NtCanRun(_ntRunning, _ntLoading)) return;"), "");
        check("Network test: o teste sob carga também não arranca com o diagnóstico a correr",
            nt.Contains("NtLoadBtn.IsEnabled = !last.NoInternet && NtCanRun(_ntRunning, _ntLoading);")
            && System.Text.RegularExpressions.Regex.IsMatch(nt, @"async void NtLoad_Click\(object sender, RoutedEventArgs e\)\n    \{\n        if \(!NtCanRun\(_ntRunning, _ntLoading\)\) return;"), "");
    }

    static void OfertaPartilha(Action<string, bool, string> check)
    {
        // Uma ligação curta (kick ou outro servidor antes do minuto) não gasta a oferta: a ligação seguinte ao mesmo servidor ainda a mostra
        var g = new ShareOfferGate();
        var a = g.Join("s1");
        check("Partilha: a espera do minuto não marca o servidor", a != 0 && !g.Offered("s1"), "");
        check("Partilha: uma ligação que acaba antes do minuto não mostra nada", !g.Offer("s1", a, stillThere: false) && !g.Offered("s1"), "");
        var b = g.Join("s1");
        check("Partilha: a ligação seguinte ao mesmo servidor ainda mostra a oferta", b != 0 && g.Offer("s1", b, stillThere: true) && g.Offered("s1"), "");
        check("Partilha: depois de mostrada, uma vez por servidor", g.Join("s1") == 0 && !g.Offer("s1", b, stillThere: true), "");

        // Duas ligações ao mesmo servidor dentro do minuto: só a última pode mostrar, e só uma vez
        var h = new ShareOfferGate();
        var p1 = h.Join("s2");
        var p2 = h.Join("s2");
        check("Partilha: com duas ligações no mesmo minuto só a última conta", !h.Offer("s2", p1, stillThere: true) && h.Offer("s2", p2, stillThere: true)
            && !h.Offer("s2", p2, stillThere: true), "");
        check("Partilha: um servidor não gasta a oferta de outro", h.Join("s3") != 0 && !h.Offered("s3"), "");

        var share = Src("Views", "MainWindow.Share.cs");
        check("Partilha: a página usa a regra (marca só quando a oferta aparece)",
            share.Contains("var join = _shareOffered.Join(server);") && share.Contains("if (!_shareOffered.Offer(server, join,")
            && !share.Contains("_shareOffered.Add(server)"), "");
    }
}
