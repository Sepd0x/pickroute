using System.IO;
using System.Text;
using SRT;
using SRT.Core;

// Correções dos achados que ficaram da varredura por áreas: um teste por correção. Só pastas temporárias.
static class CorrecoesPassagemTests
{
    static DateTime U(int y, int mo, int d, int h) => new(y, mo, d, h, 0, 0, DateTimeKind.Utc);

    static void Write(string dir, string rel, string text)
    {
        var p = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Keys() => Cs2Config.Crlf("\"config\"\n{\n\t\"bindings\"\n\t{\n\t\t\"MOUSE4\"\t\t\"+duck\"\n\t}\n}\n");

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-passagem-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            CopiaQueRestaura(check, Path.Combine(tmp, "copia"));
            ProtecaoERegions(check);
            TrocaDeIp(check);
            Servidores(check);
            Contas(check);
            AtualizadorETelemetria(check);
            IdleEConquistas(check);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    static void ProtecaoERegions(Action<string, bool, string> check)
    {
        var prot = Src("Views", "MainWindow.Protection.cs");
        // Firewall desligada: ligar a proteção avisava só com "Protection turned on"
        var on = prot.IndexOf("if (_last?.FirewallProblem is string fwOff) FirewallOffWarn(fwOff, \"Turning protection on\");", StringComparison.Ordinal);
        check("Ligar com a Firewall desligada avisa antes do \"turned on\"", on > 0 && on < prot.IndexOf("Log.Ok(\"Protection turned on.\");\n        _ = RefreshPublicIps();", StringComparison.Ordinal), "");
        check("O aviso do arranque é o mesmo", prot.Contains("void FirewallOffAtStart(string problem) => FirewallOffWarn(problem, \"At the start\");"), "");

        // SyncNow que lança ainda corre o que foi pedido entretanto (quem esperava ficava à espera para sempre)
        var sync = prot[prot.IndexOf("async Task SyncNow(bool force = false)", StringComparison.Ordinal)..];
        sync = sync[..sync.IndexOf("\n    }\n", StringComparison.Ordinal)];
        check("O SyncNow apanha o erro antes de correr o seguinte", sync.Contains("catch (Exception ex) { failed = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex); }")
            && sync.IndexOf("try { await SyncNow(again); }", StringComparison.Ordinal) < sync.IndexOf("failed?.Throw();", StringComparison.Ordinal), "");

        // Regions: Allow all sem lista que falhou volta a tentar de 2 em 2 min
        var t = new DateTime(2026, 12, 7, 20, 0, 0);
        check("Allow all falhado sem lista tenta outra vez", MainWindow.AllowAllRetryDue(false, 0, true, t, t.AddMinutes(-1)), "");
        check("Allow all espera os 2 min", !MainWindow.AllowAllRetryDue(false, 0, true, t, t.AddMinutes(1)), "");
        check("Com lista, regiões bloqueadas ou sem regra não é com ele", !MainWindow.AllowAllRetryDue(true, 0, true, t, default) && !MainWindow.AllowAllRetryDue(false, 2, true, t, default) && !MainWindow.AllowAllRetryDue(false, 0, false, t, default), "");
        var regions = Src("Views", "MainWindow.Regions.cs");
        check("A verificação de 30 s usa a regra", regions.Contains("AllowAllRetryDue(state.Infos != null, blocked.Count, state.RuleOn, DateTime.Now, state.RetryAt)")
            && regions.Contains("state.RetryAt = left ? DateTime.Now.AddMinutes(2) : default;"), "");
        // Verificação de 30 s com o conjunto velho: escolher regiões a meio não conta como "mudada por fora"
        var a = new List<string> { "fra" };
        check("O mesmo conjunto sem escolhas pelo meio conta", MainWindow.SameRegionSet(a, a, 3, 3), "");
        check("Outro conjunto ou outra escolha não conta", !MainWindow.SameRegionSet(a, new List<string> { "fra" }, 3, 3) && !MainWindow.SameRegionSet(a, a, 3, 4), "");
        check("A verificação lê o conjunto outra vez depois de ler a regra", regions.Contains("if (gone && !SameRegionSet(blocked, state.Settings.BlockedRegions, picks, state.Picks)) gone = false;"), "");

        // Save mobile data: devolver a rota que falhou espera um minuto (corria o PowerShell a cada sync)
        var t0 = new DateTime(2026, 12, 7, 20, 0, 0);
        check("Devolver que falhou há 30 s espera", Guard.MetricBackWaits(t0, t0.AddSeconds(30)), "");
        check("Passado o minuto, ou sem falha, ou relógio para trás, não espera", !Guard.MetricBackWaits(t0, t0.AddSeconds(61)) && !Guard.MetricBackWaits(default, t0) && !Guard.MetricBackWaits(t0, t0.AddMinutes(-5)), "");
        // RemoveSplitRoutes já não diz "volta à rede de casa" com as rotas ainda lá
        check("Rotas do Whole PC ainda lá não dizem que voltou", Guard.SplitRoutesLine(1) != Guard.SplitRoutesLine(0) && Guard.SplitRoutesLine(0) == "The rest of the PC goes back to the home network.", "");
    }

    static void TrocaDeIp(Action<string, bool, string> check)
    {
        var phone = Src("Views", "MainWindow.Phone.cs");
        check("O Change IP espera pelo tethering em curso", phone.Contains("if (TetherBusy) { Toast(ChangeIpTetherBusyText, Tone.Warn); return false; }")
            // o botão, o tethering depois do cabo e o passo USB tethering do Phone setup contam o pedido (Tethering); o reset sem
            // resposta e o Turn on protection contam-no na Protection.cs
            && phone.Split("await Tethering(").Length == 4, "");
        // O "on" pendente de um reset do tethering limpa-se quando o tethering volta por outro caminho
        var p = typeof(Adb).GetField("_pendingTether", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        p.SetValue(null, new Adb.PendingCommand("adb", "SER1", "svc usb setFunctions rndis"));
        Adb.TetherBack("OUTRO");
        var ficou = Adb.PendingTether != null;
        Adb.TetherBack("SER1");
        check("O tethering de volta acaba o pendente só desse telemóvel", ficou && Adb.PendingTether == null, "");
        var adb = Src("Core", "Phone", "Adb.cs");
        check("Ver o tethering ligado e pedi-lo com sucesso acabam o pendente", adb.Contains("if (on) TetherBack(serial);") && adb.Contains("if (r.Ok) TetherBack(serial);"), "");
        // O IP velho de uma verificação que acabou depois de outra mais nova não é escrito
        check("Verificação ultrapassada é velha", MainWindow.IpCheckStale(3, 4, "k", "k") && MainWindow.IpCheckStale(3, 3, "k", "j") && !MainWindow.IpCheckStale(3, 3, "k", "k"), "");
        var prot = Src("Views", "MainWindow.Protection.cs");
        check("Depois de cada pesquisa do IP a verificação revê-se", prot.Split("if (IpCheckStale(seq, _ipSeq, key, Guard.KeyOf(_last?.Candidate))) return;").Length == 4, "");
        // Sem o IP mostrado, o mesmo IP de antes conta como o mesmo (pelo histórico)
        check("O IP de antes vem do histórico quando não há mostrado", MainWindow.IpBeforeChange(null, "198.51.100.4") == "198.51.100.4" && MainWindow.IpBeforeChange("203.0.113.9", "198.51.100.4") == "203.0.113.9", "");
    }

    static void Servidores(Action<string, bool, string> check)
    {
        // Esperar o jogador sair: compara com o nome do servidor e o do perfil
        var f = new PlayerFlag { Name = "Bob", Persona = "BobSteam" };
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bob" };
        check("Ainda lá pelo nome do servidor conta", MainWindow.StillOn([f], names), "");
        check("Quem não está não conta", !MainWindow.StillOn([new PlayerFlag { Name = "Ana" }, null], names), "");
        // Esperar vaga: um servidor sem máximo (0) não tem vaga à vista
        check("Sem máximo não é vaga", !MainWindow.SlotFree(10, 0, 0) && MainWindow.SlotFree(9, 0, 10) && !MainWindow.SlotFree(10, 0, 10), "");
        // Relógio para trás: "há menos de X" não segura nada
        var t = new DateTime(2026, 12, 7, 20, 0, 0);
        check("Há 10 s está dentro de 20 s", AppClock.Within(t.AddSeconds(-10), t, TimeSpan.FromSeconds(20)), "");
        check("No futuro (relógio para trás) não está dentro", !AppClock.Within(t.AddHours(1), t, TimeSpan.FromSeconds(20)), "");
        check("O mesmo kick com o relógio para trás conta outra vez", !MainWindow.SameDisconnect(KickKind.Kick, t.AddHours(1), KickKind.Kick, t, null), "");
        var auto = Src("Views", "MainWindow.AutomationServer.cs");
        check("A vigia e a cadeia usam o relógio seguro", auto.Contains("if (AppClock.Within(_autoServerAt, DateTime.Now, WatchGap(every))) return;")
            && MainWindow.WatchGap(TimeSpan.FromSeconds(30)) == TimeSpan.FromSeconds(27)
            && auto.Contains("!AppClock.Within(_chainAskedAt, DateTime.Now, ChainEvery)"), "");
    }

    static void Contas(Action<string, bool, string> check)
    {
        var t = new DateTime(2026, 12, 7, 20, 0, 0);
        check("Login falhado há 5 min vai para o fim", MainWindow.LoginFailedLately(t.AddMinutes(-5), t), "");
        check("Há 31 min, nunca, ou no futuro, não", !MainWindow.LoginFailedLately(t.AddMinutes(-31), t) && !MainWindow.LoginFailedLately(null, t) && !MainWindow.LoginFailedLately(t.AddHours(2), t), "");
        var acc = Src("Views", "MainWindow.Accounts.cs");
        check("O Next account põe os falhados no fim e o login certo limpa", acc.Contains(".OrderBy(a => LoginFailedLately(") && acc.Contains("_loginFailedAt[a.SteamId] = DateTime.Now;") && acc.Contains("_loginFailedAt.Remove(a.SteamId);"), "");
        // Undo dos perfis: uma volta sem mudanças não substitui a cópia da última mudança
        check("Sem nada para mudar não há cópia nova", !ProfileApplier.WillChange(false, false, false, false) && ProfileApplier.WillChange(false, true, false, false), "");
        check("A cópia só se grava quando algo muda", Src("Core", "Steam", "ProfileSwitcher.cs").Contains("if (!job.Restore && WillChange(ProfileForm.NeedsForm(form), sendPicture, setPrivacy, job.ClearAliases))"), "");
        // SteamID64 a partir de 76561200000000000
        const string novo = "76561200000000005";
        check("SteamID64 novo é válido", SteamIds.IsId64(novo), "");
        check("Link de perfil com SteamID64 novo lê-se", PlayerMatch.ParseProfile("https://steamcommunity.com/profiles/" + novo).SteamId == novo, "");
        check("Fora do intervalo continua recusado", PlayerMatch.ParseProfile("https://steamcommunity.com/profiles/76561299999999999").SteamId == null, "");
        check("O Discord tapa o SteamID64 novo", DiscordText.LooksPrivate("id " + novo) && DiscordText.Clean("conta " + novo + " aqui")?.Contains(novo) != true, DiscordText.Clean("conta " + novo + " aqui") ?? "");
        check("A gravação e os links usam o mesmo padrão", Src("Core", "Recording.cs").Contains("\"|\" + SteamIds.Id64Pattern + ") && !Src("Core", "Steam", "SteamWeb.cs").Contains("7656119"), "");
    }

    static void IdleEConquistas(Action<string, bool, string> check)
    {
        var games = Src("Core", "Steam", "Local", "SteamGames.cs");
        check("Cada parte do Set tem a sua espera", games.Contains("c.Ask(HelperProtocol.OpSet, part, SetWait)") && SteamGames.SetWait > HelperConnection.AskWait, "");
        // O Stop all do Idle só pára o que está em idle
        var lista = new List<(uint, bool, GameRunState)> { (10, true, GameRunState.Running), (20, false, GameRunState.Running), (30, true, GameRunState.Stopped), (40, true, GameRunState.Starting) };
        check("Stop all do Idle deixa o jogo aberto pelos Achievements", SteamGames.IdleIds(lista).SequenceEqual(new uint[] { 10, 40 }), "");
        check("O botão e a automação usam o StopIdle", Src("Views", "MainWindow.Idle.cs").Contains("await _games.StopIdle(\"Stopped.\")")
            && Src("Views", "MainWindow.Automation.cs").Contains("await w._games.StopIdle(\"Stopped by an automation.\")"), "");
        // Idle de um jogo aberto pelos Achievements pergunta pela janela de reembolso
        var agora = new DateTime(2026, 12, 7, 20, 0, 0, DateTimeKind.Utc);
        var comprado = (uint)new DateTimeOffset(agora.AddDays(-3)).ToUnixTimeSeconds();
        check("Jogo comprado há 3 dias aberto pelos Achievements pergunta", SteamGames.IdleNeedsRefundOk(true, false, false, true, comprado, false, agora), "");
        check("Com o OK, já em idle, grátis ou a arrancar não pergunta", !SteamGames.IdleNeedsRefundOk(true, false, true, true, comprado, false, agora)
            && !SteamGames.IdleNeedsRefundOk(true, true, false, true, comprado, false, agora) && !SteamGames.IdleNeedsRefundOk(true, false, false, true, comprado, true, agora)
            && !SteamGames.IdleNeedsRefundOk(true, false, false, false, comprado, false, agora), "");
        var idleSrc = Src("Views", "MainWindow.Idle.cs");
        check("Idle anyway não perde o jogo com outro arranque a meio", idleSrc.Contains("if (_idleStarting) { Toast(Loc.T(\"Games are still starting. Try again in a moment.\"), false); return; }")
            && !idleSrc.Contains("_idleAsk.Remove(r.AppId);\n        await IdleStart(new List<uint> { r.AppId }, refundOk: true);"), "");
        check("Um jogo em idle sai de \"não arrancou\" e da pergunta", idleSrc.Contains("foreach (var s in live) { _idleFailed.Remove(s.AppId); _idleAsk.Remove(s.AppId); }"), "");
        check("Escolher o mesmo jogo outra vez não lê duas vezes", Src("Views", "MainWindow.Achievements.cs").Contains("if (!_achReading.Add(app)) return;"), "");
    }

    static void AtualizadorETelemetria(Action<string, bool, string> check)
    {
        var app = Src("App.xaml.cs");
        check("Retomar o trinco faz como no arranque", app.Contains("var (m, first) = InstanceLock.Take(InstanceName);") && !app.Contains("new Mutex(true, InstanceName, out var first)"), "");
        check("O Remove espera pela arrumação do arranque", app.Contains("StartTidy = Task.Run(async () =>")
            && Src("Views", "MainWindow.Tray.cs").Contains("await App.StartTidy.WaitAsync(TimeSpan.FromSeconds(30));"), "");
        var t = new DateTime(2026, 12, 7, 20, 0, 0, DateTimeKind.Utc);
        check("Mudar de página não escreve mais de uma vez por minuto", !Telemetry.WriteNow(true, t.AddSeconds(-20), t) && Telemetry.WriteNow(true, t.AddSeconds(-61), t) && Telemetry.WriteNow(false, t.AddSeconds(-1), t), "");
        check("O Screen usa a escrita espaçada", Src("Core", "Telemetry.cs").Contains("if (was != id) ScrollDone(was);\n        Save(throttled: true);"), "");
        check("Minutos nunca negativos nem de dias", Telemetry.Elapsed(t, t.AddHours(-2)) == 0 && Telemetry.Elapsed(t, t.AddDays(3)) == 65 && Math.Abs(Telemetry.Elapsed(t, t.AddMinutes(5)) - 5) < 1e-9, "");
        check("Último envio no futuro não segura o envio", Telemetry.Periodic(t.AddDays(2), t, 5, 1, 0) && Telemetry.SendAtClose(t.AddDays(2), t, 5, 0, 0), "");
        // Exportar para uma unidade de rede mapeada
        check("Pasta numa unidade de rede é a mesma no caminho UNC", SafeFile.SameOnMappedDrive(@"\\srv\share\Backups", @"Z:\Backups", true), "");
        check("Uma junção dentro da partilha continua recusada", !SafeFile.SameOnMappedDrive(@"\\srv\share\Outra", @"Z:\Backups", true), "");
        check("Fora de uma unidade de rede nada muda", !SafeFile.SameOnMappedDrive(@"\\srv\share\Backups", @"Z:\Backups", false) && !SafeFile.SameOnMappedDrive(@"C:\Outro", @"C:\Backups", true), "");
    }

    // A cópia das definições gravava textos que o restauro depois recusava inteiros (nota de conta > 4000, etiqueta de flag > 200,
    // nome de snapshot > 80, mais de 200 templates): a cópia "saía bem" e não servia para nada
    static void CopiaQueRestaura(Action<string, bool, string> check, string src)
    {
        var longa = new string('n', 5000);
        Write(src, "accounts.json", "{\"76561197960265729\":{\"Note\":\"" + longa + "\",\"Tags\":\"" + new string('t', 700) + "\"}}");
        Write(src, "flags.json", "[{\"Name\":\"Bob\",\"Label\":\"" + new string('l', 300) + "\",\"Color\":\"#F05A4F\"}]");
        var nome = new string('s', 120);
        Write(src, "configs/snapshots/S1/snapshot.json", "{\"Name\":\"" + nome + "\",\"Parts\":[\"Keys\"]}");
        Write(src, "configs/snapshots/S1/" + Cs2Config.SnapshotFile(CfgPart.Keys), Keys());
        Write(src, "profiles/templates.json", "[{\"Id\":\"a1\",\"Title\":\"" + new string('x', 300) + "\",\"Name\":\"{name}\",\"Summary\":\"" + new string('b', 9000) + "\"}]");

        Exception ex = null;
        byte[] bytes = null;
        try { bytes = SettingsBackup.Build(src, U(2026, 12, 7, 9), out _); } catch (Exception e) { ex = e; }
        var plan = bytes == null ? null : SettingsBackup.Inspect(new MemoryStream(bytes));
        check("Cópia com textos longos: o restauro aceita-a", plan?.Ok == true, ex?.Message ?? string.Join(" | ", plan?.Problems ?? new()));
        check("Cópia com textos longos: tudo vem (contas, flags, snapshot, template)", plan != null
            && new[] { "accounts", "flags", "snapshots", "templates" }.All(id => plan.Parts.Any(p => p.Id == id)), string.Join(",", plan?.Parts.Select(p => p.Id) ?? []));
        string Entry(string name)
        {
            if (bytes == null) return null;
            using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
            using var r = new StreamReader(zip.GetEntry(name)!.Open());
            return r.ReadToEnd();
        }
        var nota = bytes == null ? null : System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, AccountMeta>>(Entry("accounts.json")!)!["76561197960265729"].Note;
        check("A nota longa vem cortada no limite do restauro", nota?.Length == SettingsBackup.MaxAccountNote, nota?.Length.ToString() ?? "");
        var snap = bytes == null ? null : System.Text.Json.JsonSerializer.Deserialize<CfgSnapshot>(Entry("configs/snapshots/1/snapshot.json")!);
        check("O nome do snapshot vem cortado no limite", snap?.Name?.Length == SettingsBackup.MaxSnapshotName, snap?.Name?.Length.ToString() ?? "");

        // Mais templates do que uma cópia leva: a cópia diz porquê em vez de sair e ser recusada inteira
        var muitos = new StringBuilder("[");
        for (var i = 0; i <= SettingsBackup.TemplateLimit; i++) muitos.Append(i == 0 ? "" : ",").Append("{\"Id\":\"t" + i + "\",\"Title\":\"T\",\"Name\":\"{name}\"}");
        Write(src, "profiles/templates.json", muitos.Append(']').ToString());
        ex = null;
        try { SettingsBackup.Build(src, U(2026, 12, 7, 9), out _); } catch (Exception e) { ex = e; }
        check("Templates a mais: a cópia não se faz e diz porquê", ex is IOException && ex.Message == SettingsBackup.TemplatesFullText(), ex?.Message ?? "fez-se");
        check("Templates a mais: o botão New recusa no limite", Src("Views", "MainWindow.Profiles.cs").Contains("if (_templates.Count >= SettingsBackup.TemplateLimit) { Toast(SettingsBackup.TemplatesFullText(), false); return; }"), "");

        // À entrada: os sítios onde escreves estes textos cortam no mesmo limite
        var f = new PlayerFlag { Label = new string('l', 300) };
        check("A etiqueta da flag corta nos 200", f.Label.Length == 200, f.Label.Length.ToString());
        check("A nota da conta corta no limite", Src("Views", "MainWindow.Accounts.cs").Contains("PlainText.Cut(DialogInput.Text.Trim(), SettingsBackup.MaxAccountNote)"), "");
        check("O nome do snapshot corta no limite", Src("Core", "Steam", "Cs2Configs.cs").Contains("Name = PlainText.Cut(name.Trim(), SettingsBackup.MaxSnapshotName)"), "");
        check("O Build confirma com o Inspect antes de dar a cópia", Src("Core", "SettingsBackup.cs").Contains("Inspect(new MemoryStream(bytes)).Problems.FirstOrDefault(p => p != EmptyText) is string problem"), "");
    }
}
