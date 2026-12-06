#nullable enable
using System.IO;
using SRT.Core;

// A pasta de instalação antiga depois da mudança para Program Files\Pickroute: o .old de uma atualização sai antes do exe (o Windows
// tem um renome pedido para o reinício que o poria de volta no lugar do exe), os restos de uma atualização feita ainda dali
// (Pickroute.new.exe) também saem, e o servidor do adb da pasta antiga só é parado quando um adb corre mesmo de lá.
static class PastaAntigaTests
{
    public static async Task Run(Action<string, bool, string> check)
    {
        var files = Relocate.OldFiles;
        var oldIdx = Array.IndexOf(files, AppIds.LegacyExeName + AppIds.OldSuffix);
        var exeIdx = Array.IndexOf(files, AppIds.LegacyExeName);
        check("Pasta antiga: o .old sai antes do exe", oldIdx >= 0 && exeIdx >= 0 && oldIdx < exeIdx, string.Join(",", files));
        check("Pasta antiga: os restos de uma atualização feita ainda dali contam", files.Contains(AppIds.NewExeName) && files.Contains(AppIds.NewExeName + ".part"),
            string.Join(",", files));

        // .old preso (a cópia antiga ainda a fechar): o exe fica, e a pasta fica para um arranque seguinte
        using (var t = new Pasta())
        {
            var old = Path.Combine(t.P.OldDir, AppIds.LegacyExeName + AppIds.OldSuffix);
            File.WriteAllText(old, "x");
            bool gone;
            using (new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.None))
                gone = await Relocate.RemoveOldDir(t.P, LinkOnly, TimeSpan.FromMilliseconds(600), _ => { });
            check("Pasta antiga: com o .old preso, o exe fica (um reinício não traz a versão antiga de volta)", !gone && File.Exists(t.OldExe) && File.Exists(old), "");
            gone = await Relocate.RemoveOldDir(t.P, LinkOnly, TimeSpan.FromSeconds(1), _ => { });
            check("Pasta antiga: solto o .old, tudo sai no arranque seguinte", gone && !Directory.Exists(t.P.OldDir), "");
        }

        // Uma atualização feita na pasta antiga deixou Pickroute.new.exe e o .part: não prendem a pasta
        using (var t = new Pasta())
        {
            File.WriteAllText(Path.Combine(t.P.OldDir, AppIds.NewExeName), "x");
            File.WriteAllText(Path.Combine(t.P.OldDir, AppIds.NewExeName + ".part"), "x");
            var lines = new List<string>();
            var gone = await Relocate.RemoveOldDir(t.P, LinkOnly, TimeSpan.FromSeconds(1), lines.Add);
            check("Pasta antiga: os restos de Pickroute.new.exe saem e a pasta também", gone && !Directory.Exists(t.P.OldDir), string.Join(" | ", lines));
        }

        // O adb antigo só é parado quando corre mesmo da pasta antiga (kill-server pararia o servidor que estiver a correr, também o novo)
        var oldAdb = @"C:\ProgramData\CS2IPChanger\adb\adb.exe";
        var newAdb = @"C:\ProgramData\Pickroute\adb\adb.exe";
        check("adb antigo: corre da pasta antiga, é parado", Relocate.AdbRunsFrom(oldAdb, new[] { newAdb, oldAdb.ToUpperInvariant() }), "");
        check("adb antigo: só corre o da pasta nova, não se toca", !Relocate.AdbRunsFrom(oldAdb, new[] { newAdb }) && !Relocate.AdbRunsFrom(oldAdb, Array.Empty<string>()), "");

        await CopiaAnteriorAFechar(check);
        await OutraConta(check);
        await VersaoAntigaAbertaDepois(check);
        TrocaDoExeAntigo(check);
        await TrocaNoFinish(check);

        // O teste --admin procura o adb na pasta da ProgramData com o nome de agora
        var admin = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "tests", "AdminTests.cs"));
        check("Testes --admin: o adb corre de AppIds.ProgramDataDir, sem a pasta antiga escrita à mão",
            admin.Contains("Path.Combine(AppIds.ProgramDataDir, \"adb\")") && !admin.Contains("\"CS2IPChanger\", \"adb\""), "");
    }

    // Depois de uma atualização, a cópia anterior solta o cadeado antes de arrancar a nova e só depois fecha a janela, que grava as
    // settings: a mudança espera que nenhuma outra cópia corra da pasta antiga, para o SRT_Dados antigo não voltar a nascer
    static Task CopiaAnteriorAFechar(Action<string, bool, string> check)
    {
        using var t = new Pasta();
        var data = Path.Combine(t.P.OldDir, AppIds.DataFolder);
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.json"), "{\"DataMonthBytes\":1}");
        var oldRunning = Path.Combine(t.P.OldDir, AppIds.LegacyExeName + AppIds.OldSuffix);
        var newCopy = Path.Combine(t.P.NewDir, AppIds.ExeName);
        int calls = 0, sleeps = 0;
        IEnumerable<(int, string)> Running()
        {
            calls++;
            if (calls < 4) return new[] { (1, t.OldExe), (2, oldRunning), (3, newCopy) };
            // a fechar: grava as settings no SRT_Dados antigo e sai
            if (calls == 4) File.WriteAllText(Path.Combine(data, "settings.json"), "{\"DataMonthBytes\":2}");
            return new[] { (1, t.OldExe), (3, newCopy) };
        }
        Directory.CreateDirectory(t.P.NewDir);   // feita pelo passo 1 antes de mover os dados
        var closed = Relocate.WaitOlderClosed(t.P.OldDir, 1, Running, TimeSpan.FromSeconds(30), _ => sleeps++);
        var moved = closed && Relocate.MoveData(t.P, LinkOnly, TimeSpan.FromSeconds(1), new List<string>());
        check("Mudança depois de uma atualização: espera que a cópia anterior feche (ela própria e uma cópia noutra pasta não contam)", closed && sleeps == 3, $"{sleeps} esperas");
        check("Mudança depois de uma atualização: a última gravação da cópia anterior vai para a pasta nova e a antiga fica sem SRT_Dados",
            moved && !Directory.Exists(data) && File.ReadAllText(Path.Combine(t.P.NewDir, AppIds.DataFolder, "settings.json")).Contains("\"DataMonthBytes\":2"), "");

        sleeps = 0;
        var still = Relocate.WaitOlderClosed(t.P.OldDir, 1, () => new[] { (2, oldRunning) }, TimeSpan.FromMilliseconds(300), _ => { sleeps++; Thread.Sleep(50); });
        check("Mudança depois de uma atualização: se a cópia anterior não fecha, não se muda desta vez", !still && sleeps > 0, "");
        check("Mudança depois de uma atualização: uma cópia com o caminho ilegível conta como a anterior",
            !Relocate.WaitOlderClosed(t.P.OldDir, 1, () => new (int, string)[] { (2, null!) }, TimeSpan.Zero, _ => { }), "");

        var program = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Program.cs"));
        int wait = program.IndexOf("Relocate.WaitOlderClosed(p.OldDir", StringComparison.Ordinal), move = program.IndexOf("Relocate.Move(self", StringComparison.Ordinal);
        check("Mudança depois de uma atualização: o Program.Main espera antes de mover, só com --updated",
            wait > 0 && move > wait && program.LastIndexOf("args.Contains(AppIds.Args.Updated) && !Relocate.WaitOlderClosed", move, StringComparison.Ordinal) > 0, "");
        return Task.CompletedTask;
    }

    // Quem não é admin e escreve a password de um admin no UAC: a app corre como esse admin e não vê os atalhos do utilizador da
    // sessão, por isso a pasta antiga fica (o exe dela abre a cópia nova)
    static async Task OutraConta(Action<string, bool, string> check)
    {
        foreach (var same in new[] { false, true })
        {
            using var t = new Pasta();
            var reg = @"Software\SRT-Test-" + Guid.NewGuid().ToString("N")[..8];
            using var root = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(reg, true);
            try
            {
                var lines = new List<string>();
                var h = new Relocate.Hooks
                {
                    Root = root, Schtasks = (_, _) => Task.FromResult(new ProcResult(1, "")), MakeTask = (_, _) => Task.FromResult<string>(null!),
                    LinkFolders = Array.Empty<string>(), Unsafe = LinkOnly, StopAdb = _ => { }, Settle = TimeSpan.Zero, FileWait = TimeSpan.FromSeconds(1),
                    Log = lines.Add, SameUser = () => same,
                };
                Directory.CreateDirectory(t.P.NewDir);
                var f = await Relocate.Finish(t.P, Path.Combine(t.P.NewDir, AppIds.ExeName), true, h);
                if (!same)
                    check("Outra conta no UAC: a pasta antiga fica, com o exe que abre a cópia nova, e o Log diz porquê",
                        f.Ran && !f.OldDir && File.Exists(t.OldExe) && lines.Any(l => l.Contains("another Windows account")), string.Join(" | ", lines));
                else
                    check("A mesma conta: a pasta antiga sai", f.Ran && f.OldDir && !Directory.Exists(t.P.OldDir), string.Join(" | ", lines));
            }
            finally { try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(reg, false); } catch { } }
        }
        // Numa sessão com alguém à frente (este PC), quem corre os testes é quem está na sessão; no runner do CI não há ninguém
        var session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
        if (session == 0 || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") Console.WriteLine("SALTO Outra conta no UAC: sem utilizador na sessão");
        else check("Outra conta no UAC: quem corre os testes é o utilizador da sessão", Relocate.SignedInUserIsMe(), "");
    }

    const string Verdadeiro = "{\"Language\":\"pt\",\"DataMonthBytes\":123}";
    const string Vazio = "{}";

    // Uma versão sem o passo 1 (a 1.1.1) aberta da pasta antiga depois da mudança, sem outra cópia aberta: passa o aviso das
    // estatísticas e cria lá um SRT_Dados novo e vazio, mais recente que o verdadeiro. Nada passa por cima dos dados verdadeiros
    static async Task VersaoAntigaAbertaDepois(Action<string, bool, string> check)
    {
        using var t = new Pasta();
        t.Dados(t.P.NewDir, Verdadeiro);
        File.WriteAllText(Path.Combine(t.P.NewDir, AppIds.DataFolder, "accounts.json"), "[1]");
        var novo = t.Dados(t.P.OldDir, Vazio);
        File.SetLastWriteTimeUtc(Path.Combine(novo, "settings.json"), DateTime.UtcNow.AddHours(1));
        string NovoSettings() => File.ReadAllText(Path.Combine(t.P.NewDir, AppIds.DataFolder, "settings.json"));
        string VelhoSettings() => File.ReadAllText(Path.Combine(novo, "settings.json"));

        var adopt = Relocate.ShouldAdopt(t.P.NewDir, t.P);
        var moved = Relocate.Adopt(t.P, LinkOnly, TimeSpan.Zero);
        check("Versão antiga aberta depois: o passo 2 não corre e os dados verdadeiros ficam iguais",
            !adopt && !moved && NovoSettings() == Verdadeiro && File.Exists(Path.Combine(t.P.NewDir, AppIds.DataFolder, "accounts.json")), NovoSettings());
        check("Versão antiga aberta depois: o SRT_Dados vazio e mais recente não se junta nem se apaga", VelhoSettings() == Vazio, "");

        var lines = new List<string>();
        var data = Relocate.MoveData(t.P, LinkOnly, TimeSpan.Zero, lines);
        check("Versão antiga aberta depois: o passo 1 deixa cada SRT_Dados onde está",
            !data && NovoSettings() == Verdadeiro && VelhoSettings() == Vazio && lines.Any(l => l.Contains("stay where they are")), string.Join(" | ", lines));

        var gone = await Relocate.RemoveOldDir(t.P, LinkOnly, TimeSpan.FromSeconds(1), _ => { });
        check("Versão antiga aberta depois: a pasta antiga fica com o seu SRT_Dados (nunca se apaga)", !gone && VelhoSettings() == Vazio && NovoSettings() == Verdadeiro, "");
    }

    // A troca do exe antigo por esta versão, logo no passo 3: só exes, só com os dados já na pasta nova, só de uma versão mais antiga
    static void TrocaDoExeAntigo(Action<string, bool, string> check)
    {
        static Func<string, string> Versoes(string velho, string novo) => f => f.EndsWith(AppIds.LegacyExeName, StringComparison.OrdinalIgnoreCase) ? velho : novo;

        using (var t = new Pasta())
        {
            t.Dados(t.P.NewDir, Verdadeiro);
            var exe = t.NovoExe();
            var lines = new List<string>();
            bool ok;
            // aberto como o carregador do Windows abre um exe que corre (leitura, partilha de leitura e de apagar)
            using (new FileStream(t.OldExe, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                ok = Relocate.SwapOldExe(t.P, exe, Versoes("1.1.1", "1.2.0"), () => File.OpenRead(exe), LinkOnly, lines.Add);
            var aside = t.OldExe + Relocate.AsideSuffix;
            check("Troca: um exe antigo sem passo 1, mesmo a correr, passa a ser esta versão",
                ok && File.ReadAllBytes(t.OldExe).SequenceEqual(File.ReadAllBytes(exe)) && lines.Any(l => l.Contains("1.1.1")), string.Join(" | ", lines));
            check("Troca: o exe antigo fica de lado, inteiro, e não sobra nenhum .tmp",
                File.Exists(aside) && File.ReadAllText(aside) == "exe" && !File.Exists(t.OldExe + ".tmp"), "");
            check("Troca: os dados não se tocam", File.ReadAllText(Path.Combine(t.P.NewDir, AppIds.DataFolder, "settings.json")) == Verdadeiro && !Relocate.HasData(t.P.OldDir), "");
        }

        // Quando não se troca: tudo fica como estava
        foreach (var (caso, prepara, velho, novo, inseguro) in new (string, Action<Pasta>, string, string, bool)[]
        {
            ("os dados ainda estão na pasta antiga", p => { p.Dados(p.P.NewDir, Verdadeiro); p.Dados(p.P.OldDir, Verdadeiro); }, "1.1.1", "1.2.0", false),
            ("a pasta nova ainda não tem dados", p => { }, "1.1.1", "1.2.0", false),
            ("o exe antigo já é a mesma versão", p => p.Dados(p.P.NewDir, Verdadeiro), "1.2.0", "1.2.0", false),
            ("o exe antigo é mais novo", p => p.Dados(p.P.NewDir, Verdadeiro), "1.3.0", "1.2.0", false),
            ("a versão do exe antigo não se lê", p => p.Dados(p.P.NewDir, Verdadeiro), null!, "1.2.0", false),
            ("a pasta antiga pode ser mudada sem admin", p => p.Dados(p.P.NewDir, Verdadeiro), "1.1.1", "1.2.0", true),
        })
        {
            using var t = new Pasta();
            prepara(t);
            var exe = t.NovoExe();
            var ok = Relocate.SwapOldExe(t.P, exe, Versoes(velho, novo), () => File.OpenRead(exe), d => inseguro || LinkOnly(d), _ => { });
            check("Troca: não se faz quando " + caso, !ok && File.ReadAllText(t.OldExe) == "exe" && !File.Exists(t.OldExe + Relocate.AsideSuffix) && !File.Exists(t.OldExe + ".tmp"), "");
        }

        // A cópia falha, ou o sítio de lado está preso: o exe antigo fica no seu nome
        using (var t = new Pasta())
        {
            t.Dados(t.P.NewDir, Verdadeiro);
            var exe = t.NovoExe();
            var lines = new List<string>();
            var a = Relocate.SwapOldExe(t.P, exe, Versoes("1.1.1", "1.2.0"), () => throw new IOException("sem acesso"), LinkOnly, lines.Add);
            var aside = t.OldExe + Relocate.AsideSuffix;
            File.WriteAllText(aside, "preso");
            bool b;
            using (new FileStream(aside, FileMode.Open, FileAccess.Read, FileShare.None))
                b = Relocate.SwapOldExe(t.P, exe, Versoes("1.1.1", "1.2.0"), () => File.OpenRead(exe), LinkOnly, lines.Add);
            check("Troca: se falha, o exe antigo fica no seu nome, sem .tmp, e o Log diz porquê",
                !a && !b && File.ReadAllText(t.OldExe) == "exe" && !File.Exists(t.OldExe + ".tmp") && lines.Count(l => l.Contains("couldn't be replaced")) == 2, string.Join(" | ", lines));
        }

        var files = Relocate.OldFiles;
        int asideIdx = Array.IndexOf(files, AppIds.LegacyExeName + Relocate.AsideSuffix), exeIdx = Array.IndexOf(files, AppIds.LegacyExeName);
        check("Troca: o exe de lado sai antes do exe (enquanto corre, fica o exe que abre a cópia nova)", asideIdx >= 0 && asideIdx < exeIdx, string.Join(",", files));
    }

    // Pelo passo 3 inteiro: a troca vem antes da espera, e a pasta antiga acaba por sair com o exe de lado
    static async Task TrocaNoFinish(Action<string, bool, string> check)
    {
        foreach (var same in new[] { false, true })
        {
            using var t = new Pasta();
            var reg = @"Software\SRT-Test-" + Guid.NewGuid().ToString("N")[..8];
            using var root = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(reg, true);
            try
            {
                t.Dados(t.P.NewDir, Verdadeiro);
                var exe = t.NovoExe();
                var lines = new List<string>();
                var h = new Relocate.Hooks
                {
                    Root = root, Schtasks = (_, _) => Task.FromResult(new ProcResult(1, "")), MakeTask = (_, _) => Task.FromResult<string>(null!),
                    LinkFolders = Array.Empty<string>(), Unsafe = LinkOnly, StopAdb = _ => { }, Settle = TimeSpan.Zero, FileWait = TimeSpan.FromSeconds(1),
                    Log = lines.Add, SameUser = () => same,
                    VersionOf = f => f.EndsWith(AppIds.LegacyExeName, StringComparison.OrdinalIgnoreCase) ? "1.1.1" : "1.2.0", Self = () => File.OpenRead(exe),
                };
                var f = await Relocate.Finish(t.P, exe, true, h);
                if (!same)
                    check("Troca no passo 3: com a pasta antiga a ficar (outra conta), o exe dela é esta versão e abre a cópia nova",
                        f.Ran && !f.OldDir && File.ReadAllBytes(t.OldExe).SequenceEqual(File.ReadAllBytes(exe)), string.Join(" | ", lines));
                else
                    check("Troca no passo 3: a pasta antiga sai inteira, com o exe de lado", f.Ran && f.OldDir && !Directory.Exists(t.P.OldDir), string.Join(" | ", lines));
            }
            finally { try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(reg, false); } catch { } }
        }
        var src = File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", "Core", "Relocate.cs"));
        int swap = src.IndexOf("SwapOldExe(p, exe", StringComparison.Ordinal), settle = src.IndexOf("Task.Delay(h.Settle", StringComparison.Ordinal);
        check("Troca no passo 3: feita logo, antes da espera da pasta antiga", swap > 0 && settle > swap, "");
    }

    static bool LinkOnly(string dir) => Paths.IsLink(dir);

    /// <summary>Uma pasta antiga sem SRT_Dados (os dados já se mudaram), com o exe antigo, numa pasta temporária.</summary>
    sealed class Pasta : IDisposable
    {
        public readonly string Root = Path.Combine(Path.GetTempPath(), "srt-pasta-" + Guid.NewGuid().ToString("N")[..8]);
        public readonly Relocate.Places P;
        public readonly string OldExe;

        public Pasta()
        {
            P = new(Path.Combine(Root, "Program Files", "CS2 IP Changer"), Path.Combine(Root, "Program Files", "Pickroute"),
                Path.Combine(Root, "ProgramData", "CS2IPChanger"), Path.Combine(Root, "ProgramData", "Pickroute"));
            Directory.CreateDirectory(P.OldDir);
            OldExe = Path.Combine(P.OldDir, AppIds.LegacyExeName);
            File.WriteAllText(OldExe, "exe");
        }

        /// <summary>Um SRT_Dados com este settings.json na pasta dada.</summary>
        public string Dados(string dir, string settings)
        {
            var data = Path.Combine(dir, AppIds.DataFolder);
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(data, "settings.json"), settings);
            return data;
        }

        /// <summary>O exe da pasta nova (bytes que não são os do exe antigo).</summary>
        public string NovoExe()
        {
            Directory.CreateDirectory(P.NewDir);
            var exe = Path.Combine(P.NewDir, AppIds.ExeName);
            File.WriteAllBytes(exe, Enumerable.Range(0, 50_000).Select(i => (byte)(i * 13)).ToArray());
            return exe;
        }

        public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
    }
}
