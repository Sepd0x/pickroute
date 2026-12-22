using SRT.Core;

// O arranque da janela depois da 1.ª sincronização, aos passos (src/Core/StartSteps.cs): logo a seguir a ligar o PC, a janela da 1.2.4
// não respondeu durante 18 s e o Log só dizia "MainWindow.Startup". Agora cada passo tem a sua vez, o lento é nomeado no Log e um
// passo que falha não leva os seguintes.
static class ArranqueAosPassosTests
{
    public static async Task Run(Action<string, bool, string> check)
    {
        var ordem = new List<string>();
        var avisos = new List<string>();
        var falhas = new List<string>();
        var vezes = 0;
        var tempos = new Dictionary<string, TimeSpan> { ["lento"] = TimeSpan.FromSeconds(18), ["rápido"] = TimeSpan.FromMilliseconds(40) };
        TimeSpan Relogio(Action a) { a(); return tempos.GetValueOrDefault(ordem.LastOrDefault() ?? "", TimeSpan.Zero); }

        await StartSteps.Run(new (string, Action)[]
        {
            ("rápido", () => ordem.Add("rápido")),
            ("lento", () => ordem.Add("lento")),
            ("parte", () => { ordem.Add("parte"); throw new InvalidOperationException("o firewall não respondeu"); }),
            ("depois", () => ordem.Add("depois")),
        }, () => { vezes++; return Task.CompletedTask; }, avisos.Add, (n, ex) => falhas.Add(n + ": " + ex.Message), Relogio);

        check("Arranque: os passos correm pela ordem, e a janela tem a sua vez antes de cada um",
            ordem.SequenceEqual(new[] { "rápido", "lento", "parte", "depois" }) && vezes == 4, string.Join(",", ordem) + " / " + vezes);
        check("Arranque: o passo que segura a janela 2 s ou mais é nomeado no Log, com quanto tempo; os rápidos não",
            avisos.Count == 1 && avisos[0].Contains("\"lento\"") && avisos[0].Contains("18") && StartSteps.SlowLine("x", TimeSpan.FromSeconds(1.9)) == null
            && StartSteps.SlowLine("x", TimeSpan.FromSeconds(2)) != null, string.Join(" | ", avisos));
        check("Arranque: um passo que falha é dito, e os seguintes correm na mesma",
            falhas.SequenceEqual(new[] { "parte: o firewall não respondeu" }) && ordem.Last() == "depois", string.Join(" | ", falhas));

        // A janela fecha a meio (um clique já entra entre dois passos): os que faltam não correm, para não ligarem o que o fecho parou
        var feitos = new List<string>();
        var fechou = false;
        var acabou = await StartSteps.Run(new (string, Action)[] { ("um", () => { feitos.Add("um"); fechou = true; }), ("dois", () => feitos.Add("dois")) },
            () => Task.CompletedTask, _ => { }, (_, _) => { }, stop: () => fechou);
        check("Arranque: com a janela a fechar, os passos que faltam não correm", !acabou && feitos.SequenceEqual(new[] { "um" }), string.Join(",", feitos));

        // Com o relógio a sério: um passo que demora mesmo é medido
        var reais = new List<string>();
        await StartSteps.Run(new (string, Action)[] { ("dorme", () => Thread.Sleep(2100)) }, () => Task.CompletedTask, reais.Add, (_, _) => { });
        check("Arranque: com o relógio a sério, um passo de 2,1 s fica no Log", reais.Count == 1 && reais[0].Contains("\"dorme\""), string.Join(" | ", reais));
    }
}
