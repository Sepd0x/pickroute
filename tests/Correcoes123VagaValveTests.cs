using SRT;

// Wait for a slot pedido com o CS2 num jogo da Valve (um deathmatch, um casual): a espera acabava no tick seguinte com "CS2 is in
// another game now", porque um jogo da Valve acabava sempre a espera. Agora a espera guarda que começou na Valve e continua enquanto
// o CS2 estiver nesse jogo; acaba se o CS2 for por si para um servidor comunitário, ou para outro jogo da Valve depois de sair.
// Pelo comportamento dos estáticos da janela (SlotWaitStops e SlotStillOnStartValve), corridos tick a tick como a janela os corre.
static class Correcoes123VagaValveTests
{
    public static void Run(Action<string, bool, string> check)
    {
        const string x = "192.0.2.40:27015", y = "192.0.2.41:27015", z = "192.0.2.42:27015";

        check("Vaga a partir da Valve: no mesmo jogo da Valve a espera continua",
            Paragem(x, null, true, (true, null, true), (true, null, true), (true, null, true)) == -1, "");
        check("Vaga a partir da Valve: o CS2 vai por si para um servidor comunitário e a espera acaba",
            Paragem(x, null, true, (true, null, true), (true, z, false)) == 1, "");
        check("Vaga a partir da Valve: o CS2 entra no servidor esperado e a espera acaba",
            Paragem(x, null, true, (true, null, true), (true, x, false)) == 1, "");
        check("Vaga a partir da Valve: sai para o menu (não acaba) e entra noutro jogo da Valve (acaba)",
            Paragem(x, null, true, (true, null, true), (true, null, false), (true, null, true)) == 2, "");
        check("Vaga a partir da Valve: o CS2 fecha e abre noutro jogo da Valve e a espera acaba",
            Paragem(x, null, true, (false, null, false), (true, null, true)) == 1
            && Paragem(x, null, true, (false, null, true), (true, null, true)) == 1, "");

        // O resto fica igual: uma espera que começou fora da Valve acaba quando o CS2 vai para a Valve
        check("Vaga fora da Valve: no menu ou num servidor comunitário, um jogo da Valve acaba a espera",
            Paragem(x, null, false, (true, null, false), (true, null, true)) == 1
            && Paragem(x, y, false, (true, y, false), (true, null, true)) == 1, "");
        check("Vaga fora da Valve: o menu e o servidor onde já estavas continuam a não a acabar",
            Paragem(x, y, false, (true, y, false), (true, null, false), (true, y, false)) == -1, "");
    }

    /// <summary>
    /// Uma espera por vaga em <paramref name="slot"/>, começada em <paramref name="startedOn"/> (ou num jogo da Valve), corrida tick a
    /// tick como a janela a corre (SlotWaitStopsNow): o tick em que acaba, ou -1 se não acaba.
    /// </summary>
    static int Paragem(string slot, string startedOn, bool startedOnValve, params (bool Cs2, string Server, bool Valve)[] ticks)
    {
        var onStartValve = startedOnValve;
        for (var i = 0; i < ticks.Length; i++)
        {
            var (cs2, server, valve) = ticks[i];
            onStartValve = MainWindow.SlotStillOnStartValve(onStartValve, cs2, valve);
            if (cs2 && MainWindow.SlotWaitStops(slot, startedOn, server, valve, onStartValve)) return i;
        }
        return -1;
    }
}
