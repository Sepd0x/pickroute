using System.IO;
using System.IO.Compression;
using System.Text;
using SRT;
using SRT.Core;

// Cópia e restauro das definições (Core/SettingsBackup.cs) quando algo corre mal: um restauro que pára a meio, um ficheiro que não
// se lê, uma cópia grande demais para restaurar, e desfazer um restauro. Pastas temporárias com uma SRT_Dados inventada.
static class CopiaRestauroTests
{
    static DateTime U(int y, int mo, int d, int h, int mi = 0) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);

    const string KeysCfg = "\"config\"\n{\n\t\"bindings\"\n\t{\n\t\t\"w\"\t\t\"+forward\"\n\t}\n}\n";
    static readonly byte[] Jpg = { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 0xFF, 0xD9 };

    static string P(string dir, string rel) => Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));

    static void Write(string dir, string rel, string text)
    {
        var p = P(dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    static void WriteBytes(string dir, string rel, byte[] data)
    {
        var p = P(dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, data);
    }

    static string[] Asides(string dir) => Directory.GetDirectories(dir, SettingsBackup.AsideFolder + "*").Select(Path.GetFileName).ToArray()!;

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-copia-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            ParaAMeio(check, Path.Combine(tmp, "meio"));
            Bloqueado(check, Path.Combine(tmp, "bloqueado"));
            GrandeDemais(check, Path.Combine(tmp, "grande"));
            DesfazerSemFicheiro(check, Path.Combine(tmp, "desfazer"));
            DesfazerFotos(check, Path.Combine(tmp, "fotos"));
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    // Um restauro que falha depois de escrever os snapshots volta ao que havia, com a pasta dos snapshots que tinha
    static void ParaAMeio(Action<string, bool, string> check, string tmp)
    {
        var src = Path.Combine(tmp, "origem");
        Write(src, "settings.json", "{\"Mode\":\"all\",\"Language\":\"de\"}");
        Write(src, "configs/snapshots/Aim/snapshot.json", "{\"Name\":\"Aim\",\"Parts\":[\"Keys\"]}");
        Write(src, "configs/snapshots/Aim/keys.vcfg", KeysCfg);
        Write(src, "profiles/templates.json", "[{\"Id\":\"t1\",\"Title\":\"Team\",\"Name\":\"{name} | T\",\"Avatar\":\"t1-20261201120000.jpg\"}]");
        WriteBytes(src, "profiles/avatars/t1-20261201120000.jpg", Jpg);
        var plan = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(src, U(2026, 12, 5, 12), out _)));
        check("Restauro a meio: a cópia de teste passa nas verificações", plan.Ok && plan.Parts.Any(p => p.Id == "snapshots"), string.Join(" | ", plan.Problems));

        // Aqui: um snapshot antigo, e profiles/avatars é um ficheiro, por isso as fotos (o último passo, depois dos snapshots) falham
        var dst = Path.Combine(tmp, "aqui");
        Write(dst, "settings.json", "{\"Mode\":\"all\",\"Language\":\"tr\"}");
        Write(dst, "configs/snapshots/Old/snapshot.json", "{\"Name\":\"Old\",\"Parts\":[\"Keys\"]}");
        Write(dst, "configs/snapshots/Old/keys.vcfg", KeysCfg);
        Write(dst, "profiles/avatars", "not a folder");
        var settingsBefore = File.ReadAllText(P(dst, "settings.json"));
        Exception thrown = null;
        try { SettingsBackup.Restore(plan, dst, U(2026, 12, 5, 13)); } catch (Exception ex) { thrown = ex; }
        check("Restauro a meio: falha com um erro de ficheiro e diz que nada mudou", thrown is IOException && thrown is not RestoreNotUndoneException, thrown?.GetType().Name + " " + thrown?.Message);
        check("Restauro a meio: o snapshot que havia volta ao seu lugar", File.ReadAllText(P(dst, "configs/snapshots/Old/keys.vcfg")) == KeysCfg
            && File.Exists(P(dst, "configs/snapshots/Old/snapshot.json")), string.Join(", ", Directory.Exists(P(dst, "configs/snapshots")) ? Directory.GetFileSystemEntries(P(dst, "configs/snapshots")) : Array.Empty<string>()));
        check("Restauro a meio: o snapshot da cópia não fica", !Directory.Exists(P(dst, "configs/snapshots/Aim")), "");
        check("Restauro a meio: as definições ficam as de antes", File.ReadAllText(P(dst, "settings.json")) == settingsBefore, File.ReadAllText(P(dst, "settings.json")));
        check("Restauro a meio: os modelos de perfil que não havia não ficam", !File.Exists(P(dst, "profiles/templates.json")), "");
        check("Restauro a meio: não fica uma pasta de recuperação vazia (Undo last restore não a oferece)", Asides(dst).Length == 0, string.Join(", ", Asides(dst)));

        // O que não volta ao lugar diz-se, com a pasta onde ficou
        var from = Path.Combine(tmp, "pb", "configs", "snapshots");
        var to = Path.Combine(tmp, "pb", "before-restore-20261205-130000", "configs", "snapshots");
        Write(to, "Old/keys.vcfg", KeysCfg);
        Write(from, "Novo/keys.vcfg", KeysCfg);
        var notBack = SettingsBackup.PutBack(new[] { (from, to) });
        check("Repor: uma pasta ocupada no lugar não se apaga e diz-se que não voltou", notBack.SequenceEqual(new[] { from }) && File.Exists(Path.Combine(to, "Old", "keys.vcfg"))
            && File.Exists(Path.Combine(from, "Novo", "keys.vcfg")), string.Join(", ", notBack));
        Directory.Delete(Path.Combine(from, "Novo"), true);
        notBack = SettingsBackup.PutBack(new[] { (from, to) });
        check("Repor: uma pasta vazia no lugar sai e a de lado volta", notBack.Count == 0 && File.Exists(Path.Combine(from, "Old", "keys.vcfg")) && !Directory.Exists(to), string.Join(", ", notBack));
        var aside = Path.Combine(tmp, "before-restore-20261205-130000");
        check("Repor: a mensagem diz a pasta de recuperação", new RestoreNotUndoneException(aside, null).Message.Contains("before-restore-20261205-130000, in the settings folder"), new RestoreNotUndoneException(aside, null).Message);

        var bk = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Backup.cs"));
        check("Repor: a app mostra essa mensagem tal como é e não reinicia", bk.Contains("Toast(ex is RestoreNotUndoneException ? ex.Message : Loc.F(\"Nothing restored: {0}\", ex.Message), Tone.Error);")
            && bk.IndexOf("ex is RestoreNotUndoneException ? ex.Message", StringComparison.Ordinal) < bk.IndexOf("RestartAfterRestore();", StringComparison.Ordinal), "");
    }

    static Exception Catch(Action a)
    {
        try { a(); return null; } catch (Exception ex) { return ex; }
    }

    // Um ficheiro bloqueado por outro programa faz a cópia falhar (depois de tentar uns 2 s), e a cópia automática não apaga nenhuma antiga
    static void Bloqueado(Action<string, bool, string> check, string data)
    {
        Write(data, "settings.json", "{\"Mode\":\"all\"}");
        Write(data, "servers.json", "[{\"Ip\":\"198.51.100.20\",\"Port\":27015}]");
        Write(data, "configs/snapshots/Aim/snapshot.json", "{\"Name\":\"Aim\",\"Parts\":[\"Keys\"]}");
        Write(data, "configs/snapshots/Aim/keys.vcfg", KeysCfg);
        var olds = Enumerable.Range(1, SettingsBackup.AutoKeep).Select(d => $"Pickroute-auto-2026-11-0{d}_1200.zip").ToArray();
        foreach (var o in olds) Write(data, SettingsBackup.AutoFolder + "/" + o, "old");
        string[] Autos() => Directory.GetFiles(P(data, SettingsBackup.AutoFolder)).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray()!;
        var now = U(2026, 12, 6, 12);

        Exception ex;
        using (new FileStream(P(data, "servers.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            ex = Catch(() => SettingsBackup.AutoBackup(data, now));
        check("Bloqueado: a cópia automática falha e diz que ficheiro não se leu", ex is IOException && ex.Message.Contains("servers.json"), ex?.Message ?? "não falhou");
        check("Bloqueado: nenhuma cópia nova e as antigas ficam todas", Autos().SequenceEqual(olds), string.Join(", ", Autos()));

        using (new FileStream(P(data, "configs/snapshots/Aim/keys.vcfg"), FileMode.Open, FileAccess.Read, FileShare.None))
            ex = Catch(() => SettingsBackup.Build(data, now, out _));
        check("Bloqueado: a config de um snapshot bloqueada também faz a cópia falhar", ex is IOException && ex.Message.Contains("keys.vcfg"), ex?.Message ?? "não falhou");

        var file = P(data, "manual.zip");
        using (new FileStream(P(data, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            ex = Catch(() => SettingsBackup.Export(data, file, now));
        check("Bloqueado: a cópia à mão falha e não escreve o ficheiro", ex is IOException && ex.Message.Contains("settings.json") && !File.Exists(file), ex?.Message ?? "não falhou");

        // Restaurar com as definições daqui bloqueadas: sem as ler, a chave e o IP de casa daqui perdiam-se; não muda nada
        var plan = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(data, now, out _)));
        var serversBefore = File.ReadAllText(P(data, "servers.json"));
        using (new FileStream(P(data, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            ex = Catch(() => SettingsBackup.Restore(plan, data, now));
        check("Bloqueado: um restauro que não lê as definições daqui não muda nada", plan.Ok && ex is IOException && File.ReadAllText(P(data, "servers.json")) == serversBefore
            && Asides(data).Length == 0, ex?.Message ?? "não falhou");

        var made = SettingsBackup.AutoBackup(data, now);
        check("Bloqueado: sem bloqueio a cópia automática sai, passa nas verificações e só então sai a mais antiga",
            SettingsBackup.Inspect(made).Ok && Autos().Length == SettingsBackup.AutoKeep && !Autos().Contains(olds[0]) && Autos().Contains(Path.GetFileName(made)), string.Join(", ", Autos()));
    }

    // Uma cópia que o restauro recusaria por ser grande demais (mais de 48 MiB no total, um ficheiro com mais de 16 MiB) não se faz
    static void GrandeDemais(Action<string, bool, string> check, string data)
    {
        Write(data, "settings.json", "{\"Mode\":\"all\"}");
        // 13 snapshots com as 4 partes de quase 1 MiB cada: uns 54 MB por comprimir, que no .zip ficam pequenos (texto repetido)
        var big = "\"config\"\n{\n" + string.Concat(Enumerable.Repeat("\t\"w\"\t\t\"+forward\"\n", (1_048_000 - 13) / 17)) + "}\n";
        foreach (var n in Enumerable.Range(1, 13))
        {
            Write(data, $"configs/snapshots/S{n}/snapshot.json", $"{{\"Name\":\"S{n}\",\"Parts\":[\"Keys\",\"Convars\",\"Video\",\"Machine\"]}}");
            foreach (var part in Enum.GetValues<CfgPart>()) Write(data, $"configs/snapshots/S{n}/{Cs2Config.SnapshotFile(part)}", big);
        }
        var olds = Enumerable.Range(1, SettingsBackup.AutoKeep).Select(d => $"Pickroute-auto-2026-11-0{d}_1200.zip").ToArray();
        foreach (var o in olds) Write(data, SettingsBackup.AutoFolder + "/" + o, "old");
        string[] Autos() => Directory.GetFiles(P(data, SettingsBackup.AutoFolder)).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray()!;
        var now = U(2026, 12, 6, 12);

        var ex = Catch(() => SettingsBackup.Build(data, now, out _));
        check("Grande demais: a cópia não se faz e diz porquê", ex is IOException && ex.Message.Contains("too big to restore"), ex?.Message ?? "fez-se");
        ex = Catch(() => SettingsBackup.AutoBackup(data, now));
        check("Grande demais: a cópia automática falha sem apagar nenhuma antiga", ex is IOException && Autos().SequenceEqual(olds), string.Join(", ", Autos()));
        var file = P(data, "manual.zip");
        check("Grande demais: a cópia à mão não escreve o ficheiro", Catch(() => SettingsBackup.Export(data, file, now)) is IOException && !File.Exists(file), "");

        // Com 12 snapshots (uns 50 MB, abaixo dos 48 MiB) faz-se, e o restauro aceita-a
        Directory.Delete(P(data, "configs/snapshots/S13"), true);
        byte[] zip = null;
        ex = Catch(() => zip = SettingsBackup.Build(data, now, out _));
        var plan = zip == null ? null : SettingsBackup.Inspect(new MemoryStream(zip));
        check("Grande demais: abaixo do teto a cópia faz-se e passa nas verificações do restauro", ex == null && plan != null && plan.Ok, ex?.Message ?? string.Join(" | ", plan?.Problems ?? new()));

        // Um só ficheiro com mais de 16 MiB
        Directory.Delete(P(data, "configs"), true);
        Write(data, "settings.json", "{\"Mode\":\"all\",\"Note\":\"" + new string('a', 17 * 1024 * 1024) + "\"}");
        ex = Catch(() => SettingsBackup.Build(data, now, out _));
        check("Grande demais: um ficheiro acima do teto de um ficheiro diz qual", ex is IOException && ex.Message.Contains("settings.json"), ex?.Message ?? "fez-se");
    }

    // Desfazer um restauro volta ao que havia, também quando não havia ficheiro: os servidores e as marcas importados saem outra vez
    static void DesfazerSemFicheiro(Action<string, bool, string> check, string tmp)
    {
        var src = Path.Combine(tmp, "origem");
        Write(src, "settings.json", "{\"Mode\":\"all\",\"Language\":\"de\"}");
        Write(src, "servers.json", "[{\"Ip\":\"198.51.100.20\",\"Port\":27015,\"Label\":\"Retakes\"}]");
        Write(src, "flags.json", "[{\"Name\":\"cheater\",\"Label\":\"wall\"}]");
        var plan = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(src, U(2026, 12, 6, 9), out _)));

        var dst = Path.Combine(tmp, "aqui");
        Write(dst, "settings.json", "{\"Mode\":\"all\",\"Language\":\"tr\"}");
        var aside = SettingsBackup.Restore(plan, dst, U(2026, 12, 6, 10));
        check("Desfazer: o restauro traz os servidores e as marcas que aqui não havia", File.Exists(P(dst, "servers.json")) && File.Exists(P(dst, "flags.json")), "");
        check("Desfazer: a pasta de recuperação diz o que o restauro acrescentou", aside != null
            && Store.Peek<List<string>>(Path.Combine(aside, SettingsBackup.AddedFile)) is { } added && added.Contains("servers.json") && added.Contains("flags.json") && !added.Contains("settings.json"), aside ?? "");

        var undo = SettingsBackup.UndoPlan(dst, Path.GetFileName(aside!), U(2026, 12, 6, 11));
        check("Desfazer: passa nas verificações e diz o que sai", undo.Ok && undo.TakenAway.Contains("Servers") && undo.TakenAway.Contains("Player flags") && undo.TakenAway.Count == 2,
            string.Join(" | ", undo.Problems) + " / " + string.Join(", ", undo.TakenAway));
        var ask = MainWindow.RestoreQuestion(undo, null);
        check("Desfazer: a pergunta diz o que sai por não haver antes", ask.Contains("Taken away, as you had none before:\n• Servers") && ask.Contains("• Player flags"), ask);
        var aside2 = SettingsBackup.Restore(undo, dst, U(2026, 12, 6, 12));
        check("Desfazer: sem os servidores nem as marcas, como antes", !File.Exists(P(dst, "servers.json")) && !File.Exists(P(dst, "flags.json")), "");
        check("Desfazer: as definições voltam às de antes", File.ReadAllText(P(dst, "settings.json")).Contains("\"tr\""), File.ReadAllText(P(dst, "settings.json")));
        check("Desfazer: o que sai vai para a recuperação nova, nada apagado", aside2 != null && File.ReadAllText(Path.Combine(aside2, "servers.json")).Contains("198.51.100.20")
            && File.Exists(Path.Combine(aside2, "flags.json")), aside2 ?? "");

        // Só nomes de partes da cópia: outro ficheiro ou um caminho para fora da pasta ficam onde estão
        var other = Path.Combine(tmp, "outro");
        Write(other, "settings.json", "{\"Mode\":\"all\"}");
        Write(other, "servers.json", "[]");
        Write(other, "registo.log", "x");
        Write(other, "before-restore-20261206-100000/" + SettingsBackup.AddedFile, "[\"registo.log\",\"../fora.txt\",\"servers.json\",\"configs/state.json\"]");
        Write(tmp, "fora.txt", "x");
        var p2 = SettingsBackup.UndoPlan(other, "before-restore-20261206-100000", U(2026, 12, 6, 13));
        check("Desfazer: só tira partes da cópia, nunca outros ficheiros", p2.Ok && p2.TakenAway.SequenceEqual(new[] { "Servers" }) && p2.Parts.Count == 0, string.Join(", ", p2.TakenAway) + " " + string.Join(" | ", p2.Problems));
        SettingsBackup.Restore(p2, other, U(2026, 12, 6, 14));
        check("Desfazer: os outros ficheiros ficam", File.Exists(P(other, "registo.log")) && File.Exists(Path.Combine(tmp, "fora.txt")) && !File.Exists(P(other, "servers.json"))
            && File.Exists(P(other, "settings.json")), "");
    }

    // Desfazer um restauro devolve os modelos de perfil com as fotos que tinham (as fotos nunca saem da pasta dos dados)
    static void DesfazerFotos(Action<string, bool, string> check, string tmp)
    {
        byte[] jpgHere = { 0xFF, 0xD8, 0xFF, 0xE0, 9, 8, 7, 6, 0xFF, 0xD9 };
        var src = Path.Combine(tmp, "origem");
        Write(src, "settings.json", "{\"Mode\":\"all\"}");
        Write(src, "profiles/templates.json", "[{\"Id\":\"t1\",\"Title\":\"Team\",\"Name\":\"{name} | T\",\"Avatar\":\"t1-20261201120000.jpg\"}]");
        WriteBytes(src, "profiles/avatars/t1-20261201120000.jpg", Jpg);
        var plan = SettingsBackup.Inspect(new MemoryStream(SettingsBackup.Build(src, U(2026, 12, 6, 9), out _)));

        var dst = Path.Combine(tmp, "aqui");
        Write(dst, "settings.json", "{\"Mode\":\"all\"}");
        Write(dst, "profiles/templates.json", "[{\"Id\":\"t2\",\"Title\":\"Mine\",\"Name\":\"{name} | M\",\"Avatar\":\"t2-20261130100000.jpg\"}]");
        WriteBytes(dst, "profiles/avatars/t2-20261130100000.jpg", jpgHere);
        var aside = SettingsBackup.Restore(plan, dst, U(2026, 12, 6, 10));
        check("Fotos: o restauro troca os modelos e deixa as fotos na pasta dos dados", File.ReadAllText(P(dst, "profiles/templates.json")).Contains("t1")
            && File.Exists(P(dst, "profiles/avatars/t2-20261130100000.jpg")) && !File.Exists(Path.Combine(aside!, "profiles", "avatars", "t2-20261130100000.jpg")), "");

        var undo = SettingsBackup.UndoPlan(dst, Path.GetFileName(aside), U(2026, 12, 6, 11));
        check("Fotos: o desfazer passa nas verificações com o modelo de antes", undo.Ok && undo.Parts.Any(p => p.Id == "templates"), string.Join(" | ", undo.Problems));
        SettingsBackup.Restore(undo, dst, U(2026, 12, 6, 12));
        var back = Store.Load(P(dst, "profiles/templates.json"), () => new List<ProfileTemplate>());
        check("Fotos: o modelo de antes volta com a sua foto", back.Count == 1 && back[0].Id == "t2" && back[0].Avatar == "t2-20261130100000.jpg", File.ReadAllText(P(dst, "profiles/templates.json")));
        check("Fotos: a foto é a mesma", File.ReadAllBytes(P(dst, "profiles/avatars/t2-20261130100000.jpg")).SequenceEqual(jpgHere), "");
        // Uma cópia de uma pasta (sem a pasta das fotos à parte) só lê as fotos dessa pasta
        using var zip = new ZipArchive(new MemoryStream(SettingsBackup.Build(aside, U(2026, 12, 6, 13), out _)));
        check("Fotos: uma cópia normal lê as fotos só da sua pasta", !zip.Entries.Any(e => e.FullName.StartsWith("profiles/avatars/", StringComparison.Ordinal)),
            string.Join(", ", zip.Entries.Select(e => e.FullName)));
    }
}
