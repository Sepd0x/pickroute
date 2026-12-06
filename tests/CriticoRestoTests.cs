#nullable enable
using System.Diagnostics;
using System.IO;
using SRT.Core;

// 1.2: o resto da revisão crítica de 4 dez. que ficou fora da 1.1.2, cada correção com o seu teste: M6 (a troca de conta só fecha o
// Steam e o CS2 desta sessão do Windows), B3 (o owned.json depois de um acerto do relógio), B7 (Delete my stats espera pelos envios)
// e B12 (os ficheiros trocados mantêm o proprietário e as permissões).
static class CriticoRestoTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");

    public static async Task Run(CheckFn check)
    {
        M6(check);
        B3(check);
        await B7(check);
        B12(check);
    }

    // B3: o owned.json guardava a hora do arranque calculada pelo relógio (UtcNow - TickCount64). Um acerto do relógio de mais de 2 min
    // no mesmo arranque (dual boot com Linux, pilha do CMOS fraca) fazia esquecer as rotas da app até reiniciar.
    static void B3(CheckFn check)
    {
        var boot = DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64);
        var moved = new Guard.OwnedState { Boot = boot.AddHours(-3), BootId = 42 };
        check("B3: o mesmo arranque com o relógio acertado 3 h conta como o mesmo", Guard.SameBoot(moved, boot, 42));
        check("B3: outro arranque com a mesma hora conta como outro", !Guard.SameBoot(new Guard.OwnedState { Boot = boot, BootId = 41 }, boot, 42));
        check("B3: sem o contador (ficheiro antigo), a hora dentro de 2 min como antes",
            Guard.SameBoot(new Guard.OwnedState { Boot = boot.AddMinutes(1) }, boot, 42) && !Guard.SameBoot(new Guard.OwnedState { Boot = boot.AddHours(-3) }, boot, 42));
        check("B3: sem o contador do Windows agora, também pela hora", Guard.SameBoot(new Guard.OwnedState { Boot = boot, BootId = 42 }, boot, null)
            && !Guard.SameBoot(new Guard.OwnedState { Boot = boot.AddHours(-3), BootId = 42 }, boot, null) && !Guard.SameBoot(null!, boot, 42));
        check("B3: o contador passa pelo filtro do owned.json", Guard.Trusted(new Guard.OwnedState { BootId = 7 }, out _).BootId == 7);

        // O Guard a sério: owned.json com a hora 3 h ao lado e o contador deste arranque mantém a rota
        var bootId = (uint?)typeof(Guard).GetMethod("BootIdNow", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, null);
        check("B3: o Windows diz o contador de arranques", bootId != null);
        if (bootId == null) return;
        var dir = Path.Combine(Path.GetTempPath(), "srt-boot-" + Guid.NewGuid().ToString("N")[..8]);
        Untangle12Tests.OwnedDir(dir);
        var file = Path.Combine(dir, "owned.json");
        const string key = "203.0.113.9/32|9999|192.0.2.1";
        Store.Save(file, new Guard.OwnedState { Routes = new() { key }, Boot = boot.AddHours(-3), BootId = bootId });
        check("B3: o Guard lê as rotas depois de um acerto do relógio", new Guard(file, (_, _) => Task.FromResult(new ProcResult(0, ""))).Owned().Routes.Contains(key));
        Store.Save(file, new Guard.OwnedState { Routes = new() { key }, Boot = boot, BootId = bootId + 1 });
        check("B3: e esquece-as depois de reiniciar (outro contador)", !new Guard(file, (_, _) => Task.FromResult(new ProcResult(0, ""))).Owned().Routes.Contains(key));
        check("B3: o owned.json guarda o contador", Src("Core/Network/Guard.cs").Contains("Boot = BootTime, BootId = BootIdNow()"));
    }

    static readonly System.Reflection.BindingFlags Priv = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;

    // B7: "Delete my stats" não esperava pelos envios a caminho. Um sinal de 5 min com o ID antigo que chegasse depois do DELETE ficava no
    // servidor com esse ID.
    static async Task B7(CheckFn check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-forget-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        var tf = Path.Combine(tmp, "telemetry.json");
        var steps = typeof(Telemetry).GetField("ForgetWaitSteps", Priv)!;
        var oldSteps = steps.GetValue(null);
        var order = new List<string>();
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holding = true;
        Task Live() => (Task)typeof(Telemetry).GetMethod("SendLive", Priv)!.Invoke(null, null)!;
        try
        {
            Telemetry.TestSend = async (url, body) =>
            {
                var path = url[url.LastIndexOf('/')..];
                if (path == "/live" && holding) { started.TrySetResult(); await hold.Task; }
                lock (order) order.Add(path);
                return true;
            };
            Telemetry.LiveFrom(() => ("servers", false, true, false));
            Telemetry.Start(false, () => ("cs2open", "usb", new()), true, tf, off: false);
            var oldId = File.ReadAllText(tf);

            var live = Live();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var forget = Telemetry.Forget();
            await Task.Delay(400);
            check("B7: Delete my stats espera pelo sinal que vai a caminho", !forget.IsCompleted && !order.Contains("/forget"), string.Join(",", order));
            holding = false;
            await Live();
            check("B7: enquanto apaga, não sai nada novo com o ID antigo", !order.Contains("/live"), string.Join(",", order));
            hold.SetResult();
            await live;
            var ok = await forget.WaitAsync(TimeSpan.FromSeconds(10));
            check("B7: o sinal chega primeiro e só depois o pedido para apagar", ok && order.SequenceEqual(new[] { "/live", "/forget" }), string.Join(",", order));
            await Live();
            check("B7: depois de apagar, os envios voltam (com o ID novo)", order.Count(o => o == "/live") == 2 && File.ReadAllText(tf) != oldId, string.Join(",", order));

            // Um envio que não acaba: o Delete desiste, não apaga nada aqui e diz para tentar outra vez
            steps.SetValue(null, 3);
            var stuck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var started2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            holding = true;
            hold = stuck;
            started = started2;
            order.Clear();
            var before = File.ReadAllText(tf);
            var live2 = Live();
            await started2.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var gaveUp = await Telemetry.Forget().WaitAsync(TimeSpan.FromSeconds(10));
            check("B7: com um envio preso, o Delete devolve falso sem pedir ao servidor nem mudar o ID", !gaveUp && !order.Contains("/forget") && File.ReadAllText(tf) == before, string.Join(",", order));
            holding = false;
            stuck.SetResult();
            await live2;
        }
        finally
        {
            steps.SetValue(null, oldSteps);
            Telemetry.SetOff(true);
            Telemetry.TestSend = null;
            Telemetry.Start(false, () => (null, null, new()), false, Path.Combine(tmp, "reset.json"));
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    // B12: SafeFile.Write escreve um ficheiro novo e troca-o pelo antigo. Feito como admin, ficava com o proprietário Administradores e sem as
    // permissões próprias do antigo: onde o Steam não dá escrita a Users, o CS2 deixava de gravar a config.
    static void B12(CheckFn check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "srt-acl-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "config.cfg");
            File.WriteAllText(file, "old");
            var fi = new FileInfo(file);
            var users = new System.Security.Principal.SecurityIdentifier("S-1-5-32-545");   // BUILTIN\Users
            var acl = fi.GetAccessControl();
            acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(users, System.Security.AccessControl.FileSystemRights.Modify, System.Security.AccessControl.AccessControlType.Allow));
            fi.SetAccessControl(acl);
            var ownerBefore = fi.GetAccessControl().GetOwner(typeof(System.Security.Principal.SecurityIdentifier));

            SafeFile.Write(file, System.Text.Encoding.UTF8.GetBytes("new"));
            var after = new FileInfo(file).GetAccessControl();
            var explicitRules = after.GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
            check("B12: o ficheiro trocado tem o conteúdo novo", File.ReadAllText(file) == "new");
            check("B12: e mantém as permissões próprias do antigo", explicitRules.Any(r => r.IdentityReference.Equals(users) && (r.FileSystemRights & System.Security.AccessControl.FileSystemRights.Modify) == System.Security.AccessControl.FileSystemRights.Modify),
                string.Join(";", explicitRules.Select(r => r.IdentityReference + ":" + r.FileSystemRights)));
            check("B12: e o mesmo proprietário",Equals(after.GetOwner(typeof(System.Security.Principal.SecurityIdentifier)), ownerBefore));

            // Herança cortada no antigo fica cortada no novo
            acl = new FileInfo(file).GetAccessControl();
            acl.SetAccessRuleProtection(true, true);
            new FileInfo(file).SetAccessControl(acl);
            SafeFile.Write(file, System.Text.Encoding.UTF8.GetBytes("again"));
            check("B12: a herança cortada no antigo fica cortada", new FileInfo(file).GetAccessControl().AreAccessRulesProtected && File.ReadAllText(file) == "again");

            // Um ficheiro novo fica como o Windows o faz (herda da pasta)
            var fresh = Path.Combine(dir, "fresh.cfg");
            SafeFile.Write(fresh, new byte[] { 1 });
            var freshAcl = new FileInfo(fresh).GetAccessControl();
            check("B12: um ficheiro novo herda da pasta, como antes", !freshAcl.AreAccessRulesProtected
                && freshAcl.GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier)).Count == 0);
            check("B12: nenhum .srt-tmp fica para trás", !Directory.EnumerateFiles(dir, "*.srt-tmp").Any());
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // M6: GetProcessesByName vê os processos de todas as sessões do Windows (troca rápida de utilizador), e a app como admin consegue
    // fechá-los. A troca de conta fechava o Steam e o CS2 de outro utilizador deste PC.
    static void M6(CheckFn check)
    {
        var procs = new[] { (Pid: 1, Session: 1), (Pid: 2, Session: 2), (Pid: 3, Session: 1), (Pid: 4, Session: -99) };
        var mine = SessionProcesses.InSession(procs, p => p.Session == -99 ? throw new InvalidOperationException("access denied") : p.Session, 1);
        check("M6: só os processos da minha sessão", mine.Select(p => p.Pid).SequenceEqual(new[] { 1, 3 }), string.Join(",", mine));
        check("M6: um processo cuja sessão não se lê fica de fora (nunca se fecha o de outro)", !mine.Any(p => p.Pid == 4));
        check("M6: lista vazia ou nula não rebenta", SessionProcesses.InSession<int>(null!, _ => 0, 1).Count == 0);

        using var me = Process.GetCurrentProcess();
        var found = SessionProcesses.Named(me.ProcessName);
        try
        {
            check("M6: a sessão atual é a deste processo", SessionProcesses.Current == me.SessionId);
            check("M6: Named encontra este processo na sua sessão", found.Any(p => p.Id == me.Id) && found.All(p => p.SessionId == me.SessionId), found.Length.ToString());
        }
        finally { foreach (var p in found) p.Dispose(); }

        var launch = Src("Core/Steam/Cs2Launch.cs");
        var steam = Src("Core/Steam/SteamAccounts.cs");
        check("M6: o CS2 (ver, esperar, fechar) só nesta sessão", launch.Contains("public static Process[] Processes() => SessionProcesses.Named(ProcessName);")
            && !launch.Contains("GetProcessesByName"));
        check("M6: o Steam (aberto, fechado, fechar à força) só nesta sessão",
            !steam.Contains("GetProcessesByName(\"steam") && steam.Contains("SessionProcesses.Named(name)") && steam.Contains("public const string ProcessName = \"steam\";")
            && steam.Contains("IsRunning => SessionProcesses.Any(ProcessName)"));
    }
}
