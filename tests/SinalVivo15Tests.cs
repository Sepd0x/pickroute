#nullable enable
using System.IO;
using System.Reflection;
using System.Text.Json;
using SRT;
using SRT.Core;

// O sinal ao vivo (POST /v1/live) sai de 15 em 15 minutos desde a 1.2.0 (era de 5 em 5). A app continua a olhar de 5 em 5
// minutos e a contar daí os minutos com o CS2 aberto e com a proteção ligada (min_cs2, min_prot) e os arranques do CS2
// (cs2_start), como antes; só o envio passa a ser num olhar em cada três, mais o primeiro, 30 s depois do arranque.
// O Worker continua a aceitar um sinal a cada 4 minutos (as 1.1 mandam de 5 em 5) e o Agora da dashboard lê 16 minutos.
static class SinalVivo15Tests
{
    static readonly BindingFlags Priv = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static void Sample()
    {
        var m = typeof(Telemetry).GetMethod("LiveSample", Priv) ?? throw new Exception("sem LiveSample");
        if (m.Invoke(null, null) is Task t) t.Wait(TimeSpan.FromSeconds(10));
    }

    static void Set(string field, object value) => (typeof(Telemetry).GetField(field, Priv) ?? throw new Exception("sem " + field)).SetValue(null, value);

    public static void Run(Action<string, bool, string> check)
    {
        // as contas: um olhar de 5 em 5, um envio em cada três, e o contrato do Worker diz o mesmo
        check("Sinal ao vivo: envia no 1.º olhar e depois num em cada três",
            Enumerable.Range(0, 7).Select(Telemetry.LiveSendsNow).SequenceEqual(new[] { true, false, false, true, false, false, true }), "");
        var limits = TelemetryTests.Contract().GetProperty("limits");
        check("Sinal ao vivo: de 15 em 15 minutos, o que o contrato do Worker diz (liveEveryMinutes)",
            Telemetry.LiveSignalMinutes == 15 && Telemetry.LiveSampleMinutes == 5 && limits.GetProperty("liveEveryMinutes").GetInt32() == Telemetry.LiveSignalMinutes,
            limits.GetProperty("liveEveryMinutes").ToString());
        check("Sinal ao vivo: o Worker ainda aceita as 1.1, que mandam de 5 em 5 (liveGapMinutes abaixo de 5)",
            limits.GetProperty("liveGapMinutes").GetInt32() is > 0 and < Telemetry.LiveSampleMinutes, limits.GetProperty("liveGapMinutes").ToString());
        var t = Read("src", "Core", "Telemetry.cs");
        check("Sinal ao vivo: o temporizador olha de 5 em 5 minutos e chama o LiveSample, que conta antes de decidir o envio",
            t.Contains("var every = TimeSpan.FromMinutes(LiveSampleMinutes);") && t.Contains("_ = LiveSample();") && !t.Contains("_ = SendLive();")
            && t.Contains("return LiveSendsNow(_liveSample++) ? SendLive() : Task.CompletedTask;"), "");

        // a sério: 7 olhares com o CS2 aberto e a proteção ligada saem 3 sinais e contam 30 minutos de cada, e um arranque do CS2
        var tmp = Path.Combine(Path.GetTempPath(), "srt-live15-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        var sent = new List<string>();
        try
        {
            Telemetry.TestSend = (url, body) => { lock (sent) sent.Add(url); return Task.FromResult(true); };
            Telemetry.LiveFrom(() => ("connection", true, true, false));
            Telemetry.Start(false, () => ("cs2open", "usb", new()), true, Path.Combine(tmp, "telemetry.json"));
            Set("_cs2Was", false);
            Set("_protWas", false);
            for (var i = 0; i < 7; i++) Sample();
            int Lives() { lock (sent) return sent.Count(u => u.EndsWith("/live", StringComparison.Ordinal)); }
            check("Sinal ao vivo: 7 olhares (30 minutos) enviam 3 sinais", Lives() == 3, Lives().ToString());
            var counts = JsonDocument.Parse(Telemetry.NextSends()!.Report).RootElement.GetProperty("counts");
            int C(string n) => counts.TryGetProperty(n, out var v) ? v.GetInt32() : 0;
            check("Sinal ao vivo: os minutos contam-se de 5 em 5 como antes (30 de CS2, 30 de proteção, 1 arranque)",
                C("min_cs2") == 30 && C("min_prot") == 30 && C("cs2_start") == 1, $"min_cs2={C("min_cs2")} min_prot={C("min_prot")} cs2_start={C("cs2_start")}");

            // ligar outra vez (ou abrir a app) volta a enviar no primeiro olhar
            Telemetry.SetOff(true);
            Telemetry.SetOff(false);
            lock (sent) sent.Clear();
            Sample();
            check("Sinal ao vivo: depois de voltar a ligar, o 1.º olhar envia", Lives() == 1, Lives().ToString());

            // desligadas, olhar não conta nem envia
            Telemetry.SetOff(true);
            lock (sent) sent.Clear();
            for (var i = 0; i < 3; i++) Sample();
            check("Sinal ao vivo: desligadas, nada sai", Lives() == 0, Lives().ToString());
        }
        finally
        {
            Telemetry.SetOff(true);
            Telemetry.TestSend = null;
            Telemetry.Start(false, () => (null, null, new()), false, Path.Combine(tmp, "reset.json"));
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}
