using System.IO;
using SRT;
using SRT.Core;

// Erros achados a simular o que quem usa a app faz de verdade (ordem diferente, o hotspot depois do cabo, uma conta escondida,
// um ficheiro que um crash deixou vazio, instalar por cima de uma cópia antiga). Um teste por erro, pelo que a app faz, com
// telemóveis, pastas e definições de mentira: nada sai deste PC.
static class CenariosReaisTests
{
    /// <summary>Um teste que lança conta como falha com o erro, e os outros correm na mesma.</summary>
    static async Task Guarded(Action<string, bool, string> check, string name, Func<Task> test)
    {
        try { await test(); }
        catch (Exception ex) { check(name, false, ex.GetType().Name + ": " + ex.Message); }
    }

    public static async Task Run(Action<string, bool, string> check)
    {
        await Guarded(check, "Cenário: Change IP no hotspot com o método Airplane mode escolhido", () => AviaoNoHotspot(check));
    }

    // Quem usou o cabo escolheu "Airplane mode" nas definições; depois passou para o hotspot do telemóvel (o cabo só para o ADB) e
    // carregou em Change IP. O modo avião desliga o Wi-Fi do telemóvel e o hotspot com ele: o PC ficava sem ligação a cada tentativa
    // e o Android não volta a ligar o hotspot sozinho.
    static async Task AviaoNoHotspot(Action<string, bool, string> check)
    {
        var ciclos = new List<Adb.Method>();
        var textos = new List<string>();
        string recusa = null;   // o erro do ciclo de dados (null: correu bem)
        IpChangeRun.Ops Ops() => new()
        {
            Cycle = (m, _) => { ciclos.Add(m); return Task.FromResult((m == Adb.Method.MobileData ? recusa : null, m)); },
            WaitIp = (_, _) => Task.FromResult("198.51.100.77"),
            Tether = (_, _) => Task.FromResult(true),
            Measure = (_, _, _, _) => Task.FromResult<LinkQuality>(null),
            Progress = textos.Add,
        };
        var r = await IpChangeRun.Run(new(Adb.Method.Airplane, 3, 1, Hotspot: true, "203.0.113.10", [], false, false), Ops(), CancellationToken.None);
        check("Cenário: no hotspot o Change IP nunca usa o modo avião, também com Airplane mode escolhido nas definições",
            ciclos.Count > 0 && !ciclos.Contains(Adb.Method.Airplane) && r.Got == "198.51.100.77", $"ciclos: {string.Join(" ", ciclos)}, IP {r.Got}");
        check("Cenário: e o progresso não diz \"airplane mode\" numa tentativa que desliga os dados",
            textos.Count > 0 && !textos.Any(t => t.Contains("airplane", StringComparison.OrdinalIgnoreCase)), string.Join(" | ", textos));

        // O telemóvel recusa os dados: no hotspot não tenta outra vez em modo avião (o escolhido nas definições)
        ciclos.Clear();
        recusa = Adb.Refused + "svc: not found";
        r = await IpChangeRun.Run(new(Adb.Method.Airplane, 3, 1, Hotspot: true, "203.0.113.10", [], false, false), Ops(), CancellationToken.None);
        check("Cenário: no hotspot, dados recusados não voltam a tentar em modo avião",
            !ciclos.Contains(Adb.Method.Airplane) && r.Error != null, $"ciclos: {string.Join(" ", ciclos)}, erro {r.Error}");

        // No cabo o escolhido continua a valer
        ciclos.Clear();
        recusa = null;
        await IpChangeRun.Run(new(Adb.Method.Airplane, 3, 1, Hotspot: false, "203.0.113.10", [], false, false), Ops(), CancellationToken.None);
        check("Cenário: no cabo, Airplane mode escolhido continua a ir em modo avião", ciclos.SequenceEqual([Adb.Method.Airplane]), string.Join(" ", ciclos));

        // E o próprio Adb.Cycle: com o modo avião proibido (o hotspot) nada de "airplane-mode" chega ao telemóvel
        var enviados = new List<string>();
        Task<ProcResult> Shell(string cmd) { enviados.Add(cmd); return Task.FromResult(new ProcResult(0, "")); }
        var (erro, usado) = await Adb.Cycle("adb", "R58M12345AB", Adb.Method.Airplane, 0, allowAirplane: false, shell: Shell);
        check("Cenário: Adb.Cycle com o modo avião proibido (hotspot) desliga e liga os dados em vez do modo avião",
            erro == null && usado == Adb.Method.MobileData && enviados.SequenceEqual(["svc data disable", "svc data enable"]), string.Join(" | ", enviados));
    }
}
