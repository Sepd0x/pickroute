using System.IO;
using SRT;
using SRT.Core;

// Install com a mesma versão: quem tinha uma cópia de testes de uma versão e instala a final dessa versão ficava com o exe velho
// ("Version 1.2.0 is already in ..., so Install keeps it"). Agora só fica o instalado quando é mesmo o mesmo ficheiro (tamanho e
// SHA-256) ou uma versão mais nova; a mesma versão de outra build é substituída, e a janela do Install diz isso.
static class InstalarMesmaVersaoTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        // A regra: mais nova fica sem ler o ficheiro; igual só fica se for o mesmo ficheiro; mais antiga ou nenhuma é substituída
        var asked = 0;
        Func<bool> same = () => { asked++; return true; }, other = () => { asked++; return false; };
        check("Install: a mesma versão com outro exe é substituída", !Installer.KeepExe("1.2.0", "1.2.0", other) && !Installer.KeepExe("1.2.0", "1.2.0+abc", other), "");
        check("Install: a mesma versão e o mesmo exe fica", Installer.KeepExe("1.2.0", "1.2.0", same), "");
        asked = 0;
        var newer = Installer.KeepExe("1.2.1", "1.2.0", other);
        var older = Installer.KeepExe("1.1.0", "1.2.0", same);
        var none = Installer.KeepExe(null, "1.2.0", same);
        check("Install: mais nova fica, mais antiga ou nenhuma não, e o ficheiro só se lê com a mesma versão", newer && !older && !none && asked == 0, $"{asked}");
        check("Install: sem como comparar o ficheiro, a mesma versão é substituída", !Installer.KeepExe("1.2.0", "1.2.0", null), "");
        check("Install: a mesma versão (sem contar o +build), e só ela", Installer.SameVersion("1.2.0", "1.2.0+dev") && !Installer.SameVersion("1.2.1", "1.2.0")
            && !Installer.SameVersion(null, "1.2.0") && !Installer.SameVersion("lixo", "1.2.0"), "");

        // O mesmo ficheiro: tamanho e SHA-256
        var tmp = Path.Combine(Path.GetTempPath(), "pickroute-mesma-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            var a = Path.Combine(tmp, "a.exe");
            var b = Path.Combine(tmp, "b.exe");
            var c = Path.Combine(tmp, "c.exe");
            var bytes = Enumerable.Range(0, 50_000).Select(i => (byte)(i * 13)).ToArray();
            File.WriteAllBytes(a, bytes);
            File.WriteAllBytes(b, bytes);
            var changed = (byte[])bytes.Clone();
            changed[25_000] ^= 0xFF;
            File.WriteAllBytes(c, changed);
            bool sameAB, sameAC, shorter, missing;
            using (var self = File.OpenRead(a))
            {
                sameAB = Installer.SameExe(self, b);
                sameAC = Installer.SameExe(self, c);
                missing = Installer.SameExe(self, Path.Combine(tmp, "nao-existe.exe"));
            }
            File.WriteAllBytes(c, bytes[..49_000]);
            using (var self = File.OpenRead(a)) shorter = Installer.SameExe(self, c);
            check("Install: o mesmo ficheiro é igual byte a byte", sameAB, "");
            check("Install: um byte diferente, outro tamanho ou nenhum ficheiro não é o mesmo", !sameAC && !shorter && !missing, $"{sameAC} {shorter} {missing}");

            // A mudança da pasta antiga (Relocate.Move) segue a mesma regra
            var p = new Relocate.Places(Path.Combine(tmp, "antiga"), Path.Combine(tmp, "nova"), Path.Combine(tmp, "pd-antiga"), Path.Combine(tmp, "pd-nova"));
            Directory.CreateDirectory(p.OldDir);
            Directory.CreateDirectory(p.NewDir);
            var dll = typeof(AppIds).Assembly.Location;   // o Pickroute.dll desta build, com a versão do csproj
            File.Copy(dll, Relocate.NewExe(p));
            var version = Installer.InstalledVersion(p.NewDir);
            Relocate.Moved m1, m2;
            using (var self = File.OpenRead(dll)) m1 = Relocate.Move(self, version, p, d => Paths.IsLink(d));
            check("Mudança: a mesma versão e o mesmo exe fica", version != null && !m1.CopiedExe && File.ReadAllBytes(Relocate.NewExe(p)).AsSpan().SequenceEqual(File.ReadAllBytes(dll)), version ?? "sem versão");
            using (var self = File.OpenRead(a)) m2 = Relocate.Move(self, version, p, d => Paths.IsLink(d));
            check("Mudança: a mesma versão com outro exe é substituída (a antiga fica de lado)", m2.CopiedExe && File.ReadAllBytes(Relocate.NewExe(p)).AsSpan().SequenceEqual(bytes)
                && m2.Kept != null && File.ReadAllBytes(m2.Kept).AsSpan().SequenceEqual(File.ReadAllBytes(dll)), m2.Kept ?? "sem .old");
        }
        catch (Exception ex) { check("Install: mesma versão sem exceção", false, ex.Message); }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        // A janela do Install diz a verdade em cada caso
        const string From = @"C:\Users\x\Downloads", Target = @"C:\Program Files\Pickroute";
        var keepText = Loc.F("Version {0} is already in {1}, the same or newer than this one, so Install keeps it,", "1.2.0", Target);
        var otherText = Loc.F("Version {0} in {1} is another build of this same version, so Install replaces it with this one (only admins can change files there),", "1.2.0", Target);
        var otherBuild = SRT.Program.InstallText(From, Target, false, "1.2.0", "1.2.0", sameExe: () => false);
        var sameBuild = SRT.Program.InstallText(From, Target, false, "1.2.0", "1.2.0", sameExe: () => true);
        var withBlock = SRT.Program.InstallText(From, Target, false, "1.2.0", "1.2.0", blockLeft: true, sameExe: () => false);
        check("Install (janela): a mesma versão com outro exe diz que a substitui", otherBuild.Contains(otherText) && !otherBuild.Contains(keepText), otherBuild);
        check("Install (janela): o mesmo exe diz que o mantém", sameBuild.Contains(keepText) && !sameBuild.Contains(otherText), sameBuild);
        check("Install (janela): com o aviso de proteção, o mesmo texto", withBlock.Contains(otherText), "");
        var olderText = SRT.Program.InstallText(From, Target, false, "1.1.0", "1.2.0", sameExe: () => throw new InvalidOperationException("não devia ler"));
        check("Install (janela): uma versão mais antiga é substituída sem ler o ficheiro",
            olderText.Contains(Loc.F("Install replaces version {0} in {1} (only admins can change files there) with this one,", "1.1.0", Target)), olderText);

        // O Install, a janela e a mudança usam a regra nova
        var inst = Src("Core", "Installer.cs");
        var prog = Src("Program.cs");
        var reloc = Src("Core", "Relocate.cs");
        check("Install: o código usa a regra com o mesmo ficheiro", inst.Contains("KeepExe(installed, version, () => SameExe(self ??= OpenSelf(), exe))")
            && prog.Contains("() => Installer.SameAsSelf(Path.Combine(target, AppIds.ExeName))")
            && reloc.Contains("Installer.KeepExe(installed, version, () => Installer.SameExe(self, exe))"), "");
    }
}
