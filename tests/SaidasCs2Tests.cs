using System.IO;
using SRT.Core;

// Saídas do CS2 (src/Core/Steam/Cs2Exits.cs): o Windows pode dar "exited" a um CS2 que ainda corre, com STILL_ACTIVE (0x103) como
// código. Isso não é uma saída: o Log dizia "CS2 closed with error 0x00000103" a cada 5 segundos enquanto o CS2 continuava aberto.
// Uma linha por saída real, nunca 0x103 como código, e o mesmo CS2 não volta a ser vigiado depois da sua linha.
static class SaidasCs2Tests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        var start = new DateTime(2026, 1, 2, 15, 46, 20);

        // O caso visto: "exited" com 0x103 e o CS2 ainda na lista, depois o tick a cada 5 s
        var x = new Cs2Exits();
        var lines = 0;
        var first = x.Exited(1234, start, Cs2Exits.StillActive, stillListed: true);
        if (first.Report) lines++;
        for (var tick = 0; tick < 60; tick++)   // 5 minutos de ticks com o CS2 ainda aberto
        {
            if (x.ShouldWatch(1234, start)) { var again = x.Exited(1234, start, Cs2Exits.StillActive, true); if (again.Report) lines++; }
            lines += x.Gone((_, _) => true).Count;
        }
        check("CS2: 0x103 com o CS2 aberto não é saída nem volta a ser vigiado", !first.Report && lines == 0 && x.Waiting && !x.ShouldWatch(1234, start), $"{lines}");

        // Quando sai da lista: uma linha, sem código (nunca 0x103)
        var gone = x.Gone((_, _) => false);
        var gone2 = x.Gone((_, _) => false);
        check("CS2: saída real depois do 0x103 dá uma linha só, sem código", gone.Count == 1 && gone[0].Pid == 1234 && gone[0].Start == start && gone2.Count == 0
            && !x.Waiting && !x.ShouldWatch(1234, start), $"{gone.Count} {gone2.Count}");
        var late = x.Exited(1234, start, 0, false);
        check("CS2: a mesma saída não se escreve duas vezes", !late.Report, "");

        // Uma saída com código real dá a sua linha uma vez; um crash continua a ser um crash
        var y = new Cs2Exits();
        var crash = y.Exited(55, start, unchecked((int)0xC0000005), stillListed: true);
        var crash2 = y.Exited(55, start, unchecked((int)0xC0000005), false);
        check("CS2: crash com código real escreve-se uma vez", crash.Report && crash.Code == unchecked((int)0xC0000005) && !crash2.Report && !y.ShouldWatch(55, start), "");
        var ok = y.Exited(56, start.AddMinutes(1), 0, false);
        check("CS2: saída normal com código 0", ok.Report && ok.Code == 0, "");

        // 0x103 com o processo já fora da lista: saiu mesmo, mas o código não conta (sem "error 0x00000103")
        var z = new Cs2Exits();
        var odd = z.Exited(77, start, Cs2Exits.StillActive, stillListed: false);
        check("CS2: 0x103 nunca é o código da linha", odd.Report && odd.Code == null, $"{odd.Code}");

        // O mesmo id com outra hora de início é outro CS2: é vigiado
        check("CS2: id reutilizado por outro CS2 é vigiado", x.ShouldWatch(1234, start.AddMinutes(10)), "");

        // Um segundo cs2.exe aberto à mão com o CS2 já aberto sai logo (código 0): não é o CS2 a fechar. Sem linha "CS2 closed
        // normally after 0 min" nem automação de CS2 fechado; o que ficou continua vigiado e a saída dele é a que conta
        var two = new Cs2Exits();
        var main = start;
        var second = start.AddMinutes(20);
        var quick = two.Exited(9001, second, 0, stillListed: false, othersOpen: true);
        check("CS2: um segundo cs2.exe que sai logo com o CS2 aberto não é fecho", !quick.Report && !two.ShouldWatch(9001, second) && !two.Waiting, $"{quick.Report}");
        check("CS2: o que ficou continua vigiado", two.ShouldWatch(4242, main), "");
        var mainExit = two.Exited(4242, main, 0, stillListed: false, othersOpen: false);
        check("CS2: o fecho do que ficou dá a sua linha", mainExit.Report && mainExit.Code == 0, "");
        var twice = two.Exited(9001, second, 0, false, false);
        check("CS2: o segundo não conta mais tarde", !twice.Report, "");
        // O mesmo pelo tick: um 0x103 que sai da lista com outro cs2.exe vivo não é fecho; sem outro, é
        var w = new Cs2Exits();
        w.Exited(9002, second, Cs2Exits.StillActive, stillListed: true);
        w.Exited(4243, main, Cs2Exits.StillActive, stillListed: true);
        var tickGone = w.Gone((pid, _) => pid == 4243, (pid, _) => pid != 4243);
        check("CS2: pelo tick, o segundo que sai com o CS2 aberto não é fecho", tickGone.Count == 0 && w.Waiting && !w.ShouldWatch(9002, second), $"{tickGone.Count}");
        var lastGone = w.Gone((_, _) => false, (_, _) => false);
        check("CS2: pelo tick, o último a sair é o fecho", lastGone.Count == 1 && lastGone[0].Pid == 4243 && !w.Waiting, $"{lastGone.Count}");

        // Só conta como "CS2 aberto" um cs2.exe com a janela do jogo: a caixa "Source2 - Warning" (classe de diálogo do Windows),
        // uma janela escondida, uma janela de outra, ou nenhuma janela, não
        check("CS2: a janela do jogo conta como CS2 aberto", Cs2Exits.IsGameWindow("SDL_app", visible: true, owned: false), "");
        check("CS2: a caixa Source2 - Warning não é a janela do jogo", !Cs2Exits.IsGameWindow(Cs2Exits.DialogClass, true, false), "");
        check("CS2: janela escondida, de outra ou sem classe não é a janela do jogo",
            !Cs2Exits.IsGameWindow("SDL_app", false, false) && !Cs2Exits.IsGameWindow("SDL_app", true, true) && !Cs2Exits.IsGameWindow("", true, false), "");

        // O caso visto: um 2.º cs2.exe ficou parado na caixa "Source2 - Warning". Fechar o CS2 principal tem de dar a
        // linha "CS2 closed" e correr as automações; antes não dava, porque o 2.º ainda estava vivo
        var gameWindow = new HashSet<int> { 4242 };   // o principal tem a janela do jogo; o 9003 só tem a caixa de aviso
        var stuck = start.AddMinutes(30);
        var both = new List<(int, DateTime?, bool)> { (4242, main, false), (9003, stuck, false) };
        check("CS2: o 2.º parado no aviso não conta como CS2 aberto quando o principal fecha", !Cs2Exits.OthersOpen(4242, main, both, gameWindow.Contains), "");
        check("CS2: o principal com a janela do jogo conta quando o 2.º sai", Cs2Exits.OthersOpen(9003, stuck, both, gameWindow.Contains), "");
        check("CS2: um 2.º sem janela nenhuma também não conta",
            !Cs2Exits.OthersOpen(4242, main, new List<(int, DateTime?, bool)> { (4242, main, false), (9004, stuck, false) }, _ => false), "");
        check("CS2: um outro com a janela mas já saído não conta",
            !Cs2Exits.OthersOpen(4242, main, new List<(int, DateTime?, bool)> { (4242, main, false), (9005, stuck, true) }, _ => true), "");
        check("CS2: o próprio, mesmo sem hora de início, não conta como outro",
            !Cs2Exits.OthersOpen(4242, main, new List<(int, DateTime?, bool)> { (4242, null, false) }, _ => true), "");
        check("CS2: o mesmo id com outra hora de início é outro CS2",
            Cs2Exits.OthersOpen(4242, main, new List<(int, DateTime?, bool)> { (4242, main.AddMinutes(5), false) }, _ => true), "");
        var real = new Cs2Exits();
        var mainClose = real.Exited(4242, main, 0, stillListed: false, othersOpen: Cs2Exits.OthersOpen(4242, main, both, gameWindow.Contains));
        check("CS2: o fecho do principal com o 2.º parado no aviso dá a linha CS2 closed", mainClose.Report && mainClose.Code == 0, $"{mainClose.Report}");
        var r2 = new Cs2Exits();
        r2.Exited(4242, main, Cs2Exits.StillActive, stillListed: true);
        var viaTick = r2.Gone((pid, _) => pid == 9003, (pid, s) => Cs2Exits.OthersOpen(pid, s, new List<(int, DateTime?, bool)> { (9003, stuck, false) }, gameWindow.Contains));
        check("CS2: pelo tick, o principal que sai com o 2.º parado no aviso é fecho", viaTick.Count == 1 && viaTick[0].Pid == 4242, $"{viaTick.Count}");

        // A janela usa isto: vigia só o que deve, decide pelo Cs2Exits, e o tick procura os que saíram
        var watch = Src("Views", "MainWindow.SteamWatch.cs");
        var prot = Src("Views", "MainWindow.Protection.cs");
        var launch = Src("Core", "Steam", "Cs2Launch.cs");
        check("CS2: a janela passa as saídas pelo Cs2Exits", watch.Contains("_cs2Exits.ShouldWatch(p.Id, start)") && watch.Contains("_cs2Exits.Exited(pid, start, code, listed, others)")
            && watch.Contains("var others = !listed && Cs2OtherOpen(pid, start);") && watch.Contains("_cs2Exits.Gone(Cs2Listed, Cs2OtherOpen)")
            && watch.Contains("Cs2Exits.OthersOpen(pid, start, running, id => (windows ??= Cs2Launch.GameWindowPids()).Contains(id))")
            && !watch.Contains("Cs2OtherListed") && launch.Contains("Cs2Exits.IsGameWindow(cls.ToString(), IsWindowVisible(h), GetWindow(h, GwOwner) != IntPtr.Zero)")
            && watch.Contains("(Windows didn't give its exit code)") && prot.Contains("CheckCs2Gone();"), "");
        // A procura das janelas corre neste PC sem falhar (sem CS2 aberto, nenhum cs2.exe aparece nela)
        var pids = Cs2Launch.GameWindowPids();
        check("CS2: a procura das janelas do jogo corre", pids != null, "");
    }
}
