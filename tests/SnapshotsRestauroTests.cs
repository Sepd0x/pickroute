using System.IO;
using System.IO.Compression;
using System.Text;
using SRT;
using SRT.Core;

// Snapshots dos configs e cópia das definições sem perder nada: substituir um snapshot que falha a meio, a janela que não reinicia
// depois de um restauro, desfazer um restauro que tinha uma lista vazia, snapshots a mais para uma cópia, e servidores que a app
// deita fora ao abrir. Só pastas temporárias.
static class SnapshotsRestauroTests
{
    static DateTime U(int y, int mo, int d, int h, int mi = 0) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);

    static string Keys(string mouse4) => Cs2Config.Crlf("\"config\"\n{\n\t\"bindings\"\n\t{\n\t\t\"MOUSE4\"\t\t\"" + mouse4 + "\"\n\t}\n}\n");
    static string Convars(string sens) => Cs2Config.Crlf("\"config\"\n{\n\t\"convars\"\n\t{\n\t\t\"sensitivity\"\t\t\"" + sens + "\"\n\t}\n}\n");

    static CfgSet Set(string mouse4, string sens)
    {
        var s = new CfgSet();
        s.Files[CfgPart.Keys] = Keys(mouse4);
        s.Files[CfgPart.Convars] = Convars(sens);
        return s;
    }

    static string P(string dir, string rel) => Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));

    static void Write(string dir, string rel, string text)
    {
        var p = P(dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-snaprest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            SubstituirAMeio(check, Path.Combine(tmp, "substituir"));
            ReinicioFalhado(check);
            EsperaCopiaAutomatica(check);
            DesfazerListaVazia(check, Path.Combine(tmp, "vazia"));
            SnapshotsAMais(check, Path.Combine(tmp, "amais"));
            ServidoresQueSaem(check, Path.Combine(tmp, "servidores"));
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    // Substituir um snapshot: uma escrita que falha a meio deixa o snapshot antigo inteiro, nunca partes de dois
    static void SubstituirAMeio(Action<string, bool, string> check, string root)
    {
        var store = new Cs2ConfigStore(null, root) { Cs2Running = () => false };
        var old = store.SaveSnapshot("Aim", Set("+duck", "1.5"), "A");
        var oldWhen = store.FindSnapshot("Aim")!.Created;
        Exception error = null;
        // The second part of the new version can't be written where the old one is (a program holds the file)
        using (new FileStream(Path.Combine(old.Dir, Cs2Config.SnapshotFile(CfgPart.Convars)), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { store.SaveSnapshot("Aim", Set("+jump", "2.5"), "B"); }
            catch (Exception ex) { error = ex; }
        }
        var back = store.ReadSnapshot("Aim");
        bool Is(string mouse4, string sens) => Cs2Config.SameText(back.Get(CfgPart.Keys), Keys(mouse4)) && Cs2Config.SameText(back.Get(CfgPart.Convars), Convars(sens));
        var whole = error != null ? Is("+duck", "1.5") && store.FindSnapshot("Aim")!.Created == oldWhen : Is("+jump", "2.5");
        check("Snapshots: substituir que falha a meio não mistura duas versões", whole && store.Snapshots().Count == 1,
            $"{error?.GetType().Name} keys={back.Get(CfgPart.Keys)?.Contains("+jump")} sens={back.Get(CfgPart.Convars)?.Contains("2.5")}");
        check("Snapshots: a versão nova que falhou não fica para trás", !Directory.Exists(Path.Combine(root, "snapshots-new", "Aim")), "");

        // Sem nada a impedir: a versão nova inteira, a antiga já não está em lado nenhum
        var s2 = store.SaveSnapshot("Aim", Set("+jump", "2.5"), "B");
        back = store.ReadSnapshot("Aim");
        check("Snapshots: substituir troca o snapshot inteiro", Is("+jump", "2.5") && store.FindSnapshot("Aim")!.From == "B" && s2.Dir == old.Dir
            && !Directory.Exists(Path.Combine(root, "snapshots-old", "Aim")) && store.Snapshots().Count == 1, "");

        // Uma parte que a versão nova já não tem sai com a troca
        var one = new CfgSet();
        one.Files[CfgPart.Keys] = Keys("+use");
        store.SaveSnapshot("Aim", one, "C");
        back = store.ReadSnapshot("Aim");
        check("Snapshots: a versão nova sem uma parte não traz a da antiga", back.Files.Count == 1 && back.Get(CfgPart.Convars) == null, string.Join(",", back.Files.Keys));

        // Um snapshot novo com a pasta dos snapshots por criar
        var fresh = new Cs2ConfigStore(null, Path.Combine(root, "novo")) { Cs2Running = () => false };
        fresh.SaveSnapshot("Main", Set("+duck", "1"), "A");
        check("Snapshots: o primeiro snapshot grava-se", fresh.Snapshots().Count == 1 && fresh.ReadSnapshot("Main").Files.Count == 2, "");

        // A app fechada entre as duas mudanças de nome: a versão antiga volta ao abrir; uma nova por trocar sai
        var cut = Path.Combine(root, "cortado");
        Write(cut, "snapshots-old/Retakes/snapshot.json", "{\"Name\":\"Retakes\",\"Parts\":[\"Keys\"]}");
        Write(cut, "snapshots-old/Retakes/" + Cs2Config.SnapshotFile(CfgPart.Keys), Keys("+duck"));
        Write(cut, "snapshots-new/Retakes/snapshot.json", "{\"Name\":\"Retakes\",\"Parts\":[\"Keys\"]}");
        Write(cut, "snapshots-new/Retakes/" + Cs2Config.SnapshotFile(CfgPart.Keys), Keys("+jump"));
        var again = new Cs2ConfigStore(null, cut) { Cs2Running = () => false };
        check("Snapshots: uma troca cortada volta ao snapshot antigo",
            again.Snapshots().Count == 1 && Cs2Config.SameText(again.ReadSnapshot("Retakes").Get(CfgPart.Keys), Keys("+duck"))
            && !Directory.Exists(Path.Combine(cut, "snapshots-old", "Retakes")) && !Directory.Exists(Path.Combine(cut, "snapshots-new")), "");

        // Uma troca que falhou duas vezes (a versão nova e o regresso) deixou a única cópia de "Retakes/A" em snapshots-old, com a app
        // aberta: guardar "Retakes_A" (a mesma pasta) não a apaga, vai para uma pasta livre, e ao abrir outra vez estão as duas
        var duas = Path.Combine(root, "duasfalhas");
        var aberta = new Cs2ConfigStore(null, duas) { Cs2Running = () => false };
        Write(duas, "snapshots-old/Retakes_A/snapshot.json", "{\"Name\":\"Retakes/A\",\"Parts\":[\"Keys\"]}");
        Write(duas, "snapshots-old/Retakes_A/" + Cs2Config.SnapshotFile(CfgPart.Keys), Keys("+duck"));
        var outro = aberta.SaveSnapshot("Retakes_A", Set("+jump", "2"), "B");
        var depois = new Cs2ConfigStore(null, duas) { Cs2Running = () => false };
        check("Snapshots: guardar um nome com a mesma pasta de um snapshot à espera em snapshots-old não o apaga",
            Path.GetFileName(outro.Dir) == "Retakes_A-2" && depois.Snapshots().Count == 2
            && Cs2Config.SameText(depois.ReadSnapshot("Retakes/A").Get(CfgPart.Keys), Keys("+duck"))
            && Cs2Config.SameText(depois.ReadSnapshot("Retakes_A").Get(CfgPart.Keys), Keys("+jump")), string.Join(", ", depois.Snapshots().Select(x => x.Name + "@" + Path.GetFileName(x.Dir))));
    }

    // Se a cópia nova não arranca depois de um restauro, esta volta a vigiar (o ciclo que segue o telemóvel e a proteção)
    static void ReinicioFalhado(Action<string, bool, string> check)
    {
        var bk = Src("Views", "MainWindow.Backup.cs");
        var at = bk.IndexOf("void RestartAfterRestore()", StringComparison.Ordinal);
        var end = bk.IndexOf("void AfterRestoreStart()", at, StringComparison.Ordinal);
        var body = at >= 0 && end > at ? bk[at..end] : "";
        var stop = body.IndexOf("_tick.Stop();", StringComparison.Ordinal);
        var failed = body.IndexOf("catch (Exception ex)", StringComparison.Ordinal);
        check("Restauro: se não reinicia, o ciclo da proteção volta a correr", stop >= 0 && failed > stop && body.IndexOf("_tick.Start();", failed, StringComparison.Ordinal) > failed, "");
    }

    // Um restauro (ou desfazer o último) não mexe nos ficheiros enquanto a cópia automática os lê: espera por ela, ou recusa e diz porquê
    static void EsperaCopiaAutomatica(Action<string, bool, string> check)
    {
        var vezes = 0;
        var acabou = MainWindow.WaitWhile(() => ++vezes < 4, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(5)).GetAwaiter().GetResult();
        var nunca = MainWindow.WaitWhile(() => true, TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(10)).GetAwaiter().GetResult();
        var livre = 0;
        var jaLivre = MainWindow.WaitWhile(() => { livre++; return false; }, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(5)).GetAwaiter().GetResult();
        check("Restauro: espera pela cópia automática que acaba, desiste da que não acaba, e não espera sem nada a correr",
            acabou && vezes == 4 && !nunca && jaLivre && livre == 1, $"{acabou} {vezes} {nunca} {jaLivre} {livre}");

        var bk = Src("Views", "MainWindow.Backup.cs");
        int Depois(string de, string marca) { var a = bk.IndexOf(de, StringComparison.Ordinal); return a < 0 ? -1 : bk.IndexOf(marca, a, StringComparison.Ordinal); }
        var restauro = Depois("async void RestoreBackup_Click", "if (!await AutoBackupDone()) return;");
        var desfazer = Depois("async void UndoRestore_Click", "if (!await AutoBackupDone()) return;");
        check("Restauro: o restauro e o desfazer esperam pela cópia automática antes de escrever",
            restauro > 0 && restauro < Depois("async void RestoreBackup_Click", "RestoreAndRestart(plan, \"Backup restored\");")
            && desfazer > 0 && desfazer < Depois("async void UndoRestore_Click", "RestoreAndRestart(plan, \"Last restore undone\");")
            && bk.Contains("await WaitWhile(() => _autoBackupRunning,")
            && bk.Contains("Loc.T(\"Nothing restored: an automatic backup is still being saved. Try again in a minute.\")"), "");
    }

    // Desfazer um restauro devolve uma lista que antes estava vazia (servers.json com "[]"), em vez de deixar a restaurada
    static void DesfazerListaVazia(Action<string, bool, string> check, string tmp)
    {
        var src = Path.Combine(tmp, "origem");
        Write(src, "servers.json", "[{\"Ip\":\"198.51.100.20\",\"Port\":27015,\"Label\":\"Retakes\"}]");
        var plan = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(src, U(2026, 12, 6, 9), out _)));

        // Só os servidores na cópia
        var dst = Path.Combine(tmp, "aqui");
        Write(dst, "settings.json", "{\"Mode\":\"all\",\"Language\":\"tr\"}");
        Write(dst, "servers.json", "[]");
        var aside = SettingsBackup.Restore(plan, dst, U(2026, 12, 6, 10));
        check("Lista vazia: o restauro traz os servidores", Store.Peek<List<ServerItem>>(P(dst, "servers.json")) is { Count: 1 }, "");
        var undo = SettingsBackup.UndoPlan(dst, Path.GetFileName(aside!), U(2026, 12, 6, 11));
        check("Lista vazia: desfazer passa nas verificações", undo.Ok, string.Join(" | ", undo.Problems));
        if (undo.Ok) SettingsBackup.Restore(undo, dst, U(2026, 12, 6, 12));
        check("Lista vazia: desfazer deixa a lista vazia como estava", Store.Peek<List<ServerItem>>(P(dst, "servers.json")) is { Count: 0 }, File.ReadAllText(P(dst, "servers.json")));

        // Com as definições também na cópia
        var src2 = Path.Combine(tmp, "origem2");
        Write(src2, "settings.json", "{\"Mode\":\"all\",\"Language\":\"de\"}");
        Write(src2, "servers.json", "[{\"Ip\":\"198.51.100.20\",\"Port\":27015}]");
        Write(src2, "flags.json", "[{\"Name\":\"cheater\",\"Label\":\"wall\"}]");
        var plan2 = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(src2, U(2026, 12, 6, 9), out _)));
        var dst2 = Path.Combine(tmp, "aqui2");
        Write(dst2, "settings.json", "{\"Mode\":\"all\",\"Language\":\"tr\"}");
        Write(dst2, "servers.json", "[]");
        Write(dst2, "flags.json", "[]");
        var aside2 = SettingsBackup.Restore(plan2, dst2, U(2026, 12, 6, 10));
        var undo2 = SettingsBackup.UndoPlan(dst2, Path.GetFileName(aside2!), U(2026, 12, 6, 11));
        SettingsBackup.Restore(undo2, dst2, U(2026, 12, 6, 12));
        check("Lista vazia: com as definições, servidores e marcas voltam vazios",
            Store.Peek<List<ServerItem>>(P(dst2, "servers.json")) is { Count: 0 } && Store.Peek<List<PlayerFlag>>(P(dst2, "flags.json")) is { Count: 0 }
            && File.ReadAllText(P(dst2, "settings.json")).Contains("\"tr\""), File.ReadAllText(P(dst2, "servers.json")));
        var ask = MainWindow.RestoreQuestion(undo2, null);
        check("Lista vazia: a pergunta de desfazer diz que os servidores voltam", ask.Contains("• Servers"), ask);

        // Uma pasta de snapshots vazia antes: os snapshots restaurados saem ao desfazer, nada apagado
        var src3 = Path.Combine(tmp, "origem3");
        Write(src3, "configs/snapshots/Aim/snapshot.json", "{\"Name\":\"Aim\",\"Parts\":[\"Keys\"]}");
        Write(src3, "configs/snapshots/Aim/" + Cs2Config.SnapshotFile(CfgPart.Keys), Keys("+duck"));
        var plan3 = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(src3, U(2026, 12, 6, 9), out _)));
        var dst3 = Path.Combine(tmp, "aqui3");
        Write(dst3, "settings.json", "{\"Mode\":\"all\"}");
        Directory.CreateDirectory(P(dst3, "configs/snapshots"));
        var aside3 = SettingsBackup.Restore(plan3, dst3, U(2026, 12, 6, 10));
        var undo3 = SettingsBackup.UndoPlan(dst3, Path.GetFileName(aside3!), U(2026, 12, 6, 11));
        var aside4 = undo3.Ok ? SettingsBackup.Restore(undo3, dst3, U(2026, 12, 6, 12)) : null;
        check("Lista vazia: desfazer tira os snapshots que antes não havia", undo3.Ok && !Directory.Exists(P(dst3, "configs/snapshots/Aim"))
            && aside4 != null && File.Exists(P(aside4, "configs/snapshots/Aim/snapshot.json")), string.Join(" | ", undo3.Problems));
    }

    // Uma cópia com mais snapshots do que um restauro aceita diz quais ficaram de fora, em vez de dizer só que guardou
    static void SnapshotsAMais(Action<string, bool, string> check, string src)
    {
        var limit = SettingsBackup.SnapshotLimit;
        for (var i = 1; i <= limit + 1; i++)
        {
            var name = $"S{i:000}";
            Write(src, $"configs/snapshots/{name}/snapshot.json", "{\"Name\":\"" + name + "\",\"Parts\":[\"Keys\"]}");
            Write(src, $"configs/snapshots/{name}/" + Cs2Config.SnapshotFile(CfgPart.Keys), Keys("+duck"));
        }
        var bytes = SettingsBackup.Build(src, U(2026, 12, 6, 9), out var parts, out var leftOut);
        var plan = SettingsBackup.Inspect(new MemoryStream(bytes));
        check("Snapshots a mais: a cópia diz qual ficou de fora", leftOut.SequenceEqual(new[] { $"S{limit + 1:000}" })
            && parts.First(p => p.Id == "snapshots").Count == limit && plan.Ok, string.Join(",", leftOut));
        var said = MainWindow.BackupSavedText("b.zip", leftOut.Count);
        check("Snapshots a mais: a mensagem da cópia diz quantos e o limite", said.StartsWith("Backup saved: b.zip.") && said.Contains($"as a backup holds {limit} at most: 1."), said);
        check("Snapshots a mais: sem nada de fora, a mensagem é a de sempre", MainWindow.BackupSavedText("b.zip") == "Backup saved: b.zip. Your Steam Web API key isn't in it.", "");
        check("Snapshots a mais: o Log diz os nomes", SettingsBackup.LeftOutLog(leftOut) == $"1 config snapshot left out, as a backup holds {limit} at most (\"S{limit + 1:000}\").", SettingsBackup.LeftOutLog(leftOut));

        // Desfazer o último restauro com uma pasta de recuperação acima do limite: a pergunta diz quantos ficam de fora e onde ficam
        var dados = Path.Combine(Path.GetDirectoryName(src)!, "amais-desfazer");
        const string pasta = "before-restore-20261206-100000";
        for (var i = 1; i <= limit + 1; i++)
        {
            var name = $"S{i:000}";
            Write(dados, $"{pasta}/configs/snapshots/{name}/snapshot.json", "{\"Name\":\"" + name + "\",\"Parts\":[\"Keys\"]}");
            Write(dados, $"{pasta}/configs/snapshots/{name}/" + Cs2Config.SnapshotFile(CfgPart.Keys), Keys("+duck"));
        }
        var undo = SettingsBackup.UndoPlan(dados, pasta, U(2026, 12, 6, 11));
        var pergunta = MainWindow.RestoreQuestion(undo, null);
        check("Snapshots a mais: desfazer o restauro diz quais ficam de fora e em que pasta ficam",
            undo.Ok && undo.SnapshotsLeftOut.SequenceEqual(new[] { $"S{limit + 1:000}" }) && undo.SnapshotsLeftIn == pasta
            && pergunta.Contains($"Config snapshots left out, as a backup holds {limit} at most: 1. They stay in {pasta}, in the settings folder."), pergunta);
        check("Snapshots a mais: sem nada de fora, a pergunta não fala nisso",
            !MainWindow.RestoreQuestion(plan, null).Contains("left out"), "");
        check("Snapshots a mais: desfazer usa a construção que devolve o que ficou de fora e o Log diz os nomes",
            Src("Core", "SettingsBackup.cs").Contains("Build(aside, now, out var parts, out var leftOut, avatarsFrom: Rel(dataDir, AvatarsDir));")
            && Src("Views", "MainWindow.Backup.cs").Contains("if (plan.SnapshotsLeftOut.Count > 0) Log.Warn(\"Undo last restore: \" + SettingsBackup.LeftOutLog(plan.SnapshotsLeftOut)"), "");

        Directory.Delete(P(src, $"configs/snapshots/S{limit + 1:000}"), true);
        SettingsBackup.Build(src, U(2026, 12, 6, 9), out _, out var none);
        check("Snapshots a mais: no limite, nada fica de fora", none.Count == 0, "");

        var bk = Src("Views", "MainWindow.Backup.cs");
        var core = Src("Core", "SettingsBackup.cs");
        check("Snapshots a mais: a cópia à mão e a automática dizem-no",
            bk.Contains("SettingsBackup.Export(Paths.Data, dlg.FileName, DateTime.Now, out var leftOut);") && bk.Contains("BackupSavedText(Path.GetFileName(file), leftOut.Count), leftOut.Count > 0 ? Tone.Warn : Tone.Ok")
            && core.Contains("Export(dataDir, path, now, out var leftOut);") && core.Contains("if (leftOut.Count > 0) Log.WarnOnce(\"auto-backup-snapshots\""), "");
    }

    // O restauro só conta e só escreve os servidores que a lista guarda ao abrir (IPv4 público, porto 1 a 65535, uma vez cada)
    static void ServidoresQueSaem(Action<string, bool, string> check, string tmp)
    {
        var src = Path.Combine(tmp, "origem");
        Write(src, "servers.json", "[{\"Ip\":\"198.51.100.20\",\"Port\":0}]");
        var plan = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(src, U(2026, 12, 6, 9), out _)));
        check("Servidores: um só servidor com porto 0 não conta como servidor a restaurar", !plan.Ok && !plan.Parts.Any(p => p.Id == "servers"),
            string.Join(", ", plan.Parts.Select(p => $"{p.Id} {p.Count}")));

        var src2 = Path.Combine(tmp, "origem2");
        Write(src2, "settings.json", "{\"Mode\":\"all\"}");
        Write(src2, "servers.json", "[{\"Ip\":\"198.51.100.20\",\"Port\":0},{\"Ip\":\"10.0.0.5\",\"Port\":27015},{\"Ip\":\"not an ip\",\"Port\":27015}]");
        var plan2 = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(src2, U(2026, 12, 6, 9), out _)));
        var dst = Path.Combine(tmp, "aqui");
        Write(dst, "settings.json", "{\"Mode\":\"all\"}");
        Write(dst, "servers.json", "[{\"Ip\":\"203.0.113.7\",\"Port\":27015}]");
        if (plan2.Ok) SettingsBackup.Restore(plan2, dst, U(2026, 12, 6, 10));
        check("Servidores: nenhum que fique, a lista daqui não é trocada por uma vazia",
            plan2.Ok && !plan2.Parts.Any(p => p.Id == "servers") && Store.Peek<List<ServerItem>>(P(dst, "servers.json")) is [{ Ip: "203.0.113.7" }], File.ReadAllText(P(dst, "servers.json")));

        var src3 = Path.Combine(tmp, "origem3");
        Write(src3, "servers.json", "[{\"Ip\":\"198.51.100.20\",\"Port\":27015,\"Label\":\"A\"},{\"Ip\":\"198.51.100.20\",\"Port\":27015,\"Label\":\"B\"},{\"Ip\":\"192.168.1.10\",\"Port\":27015},{\"Ip\":\"198.51.100.21\",\"Port\":70000}]");
        // Port 70000 doesn't pass the backup's own check: the backup the restore would refuse isn't made, and says why
        Exception badEx = null;
        try { SettingsBackup.Build(src3, U(2026, 12, 6, 9), out _); } catch (Exception e) { badEx = e; }
        check("Servidores: porto acima de 65535 não faz uma cópia que o restauro recusa", badEx is IOException && badEx.Message.Contains("servers.json"), badEx?.Message ?? "fez-se");
        Write(src3, "servers.json", "[{\"Ip\":\"198.51.100.20\",\"Port\":27015,\"Label\":\"A\"},{\"Ip\":\"198.51.100.20\",\"Port\":27015,\"Label\":\"B\"},{\"Ip\":\"192.168.1.10\",\"Port\":27015},{\"Ip\":\"198.51.100.21\",\"Port\":27016}]");
        var plan3 = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(src3, U(2026, 12, 6, 9), out _)));
        var dst3 = Path.Combine(tmp, "aqui3");
        Write(dst3, "settings.json", "{\"Mode\":\"all\"}");
        if (plan3.Ok) SettingsBackup.Restore(plan3, dst3, U(2026, 12, 6, 10));
        var got = Store.Peek<List<ServerItem>>(P(dst3, "servers.json"));
        check("Servidores: a pergunta conta os que ficam e o restauro escreve só esses",
            plan3.Parts.FirstOrDefault(p => p.Id == "servers")?.Count == 2 && got is { Count: 2 } && got[0].Label == "A" && got[1].Ip == "198.51.100.21",
            string.Join(", ", plan3.Parts.Select(p => $"{p.Id} {p.Count}")));

        var ips = new[] { "198.51.100.20", "10.0.0.5", "100.64.1.1", "127.0.0.1", "010.1.1.1", "198.18.0.1", Net.EchoIp, "8.8.8.8", " 1.1.1.1", null };
        check("Servidores: a janela e o restauro usam a mesma regra", ips.All(ip => MainWindow.ValidIp(ip) == ServerAddress.ValidIp(ip) && MainWindow.IsLocalNet(ip) == ServerAddress.IsLocalNet(ip)), "");
        check("Servidores: a lista da janela guarda-os com a mesma regra", Src("Views", "MainWindow.Servers.cs").Contains("foreach (var s in ServerAddress.Kept(list))"), "");
    }
}
