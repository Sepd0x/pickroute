using System.IO;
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
        check("Repor: a mensagem diz a pasta de recuperação", new RestoreNotUndoneException(aside, null).Message.Contains("SRT_Dados\\before-restore-20261205-130000"), new RestoreNotUndoneException(aside, null).Message);

        var bk = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Views", "MainWindow.Backup.cs"));
        check("Repor: a app mostra essa mensagem tal como é e não reinicia", bk.Contains("Toast(ex is RestoreNotUndoneException ? ex.Message : Loc.F(\"Nothing restored: {0}\", ex.Message), Tone.Error);")
            && bk.IndexOf("ex is RestoreNotUndoneException ? ex.Message", StringComparison.Ordinal) < bk.IndexOf("RestartAfterRestore();", StringComparison.Ordinal), "");
    }
}
