#nullable enable
using System.Diagnostics;
using System.IO;
using SRT.Core;

// 1.2: o resto da revisão crítica de 4 dez. que ficou fora da 1.1.2, cada correção com o seu teste: M6 (a troca de conta só fecha o
// Steam e o CS2 desta sessão do Windows) e B3 (o owned.json depois de um acerto do relógio).
static class CriticoRestoTests
{
    public delegate void CheckFn(string name, bool ok, string detail = "");

    static string Src(string rel) => File.ReadAllText(Path.Combine(SecurityTests.Repo(), "src", rel)).Replace("\r\n", "\n");

    public static async Task Run(CheckFn check)
    {
        M6(check);
        B3(check);
        await Task.CompletedTask;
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
            !steam.Contains("GetProcessesByName(\"steam") && steam.Contains("SessionProcesses.Named(name)") && steam.Contains("IsRunning => SessionProcesses.Any(\"steam\")"));
    }
}
