#nullable enable
using System.IO;
using System.Net;
using System.Net.Http;
using SRT;
using SRT.Core;

// O sinal de app aberta (GET /v1/open, a cada 30 minutos) não sai do PC do programador, como a primeira abertura (1.2.3) já não saía.
// Antes saía: a cópia do programador e as builds de teste nesse PC contavam como apps abertas e enchiam as janelas que a frescura da
// dashboard soma desde o último relatório real. Pelo comportamento: o pedido num Worker falso, com a marca do PC lida dos ficheiros
// como a app a lê (Telemetry.DevPcMarked). Nenhum pedido sai do PC.
static class SinalAbertaPcDevTests
{
    const string W = Updater.WorkerBase;

    sealed class FakeWorker : HttpMessageHandler
    {
        public readonly List<string> Seen = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Seen.Add(r.Method.Method + " " + r.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }

    static Settings On(bool test = false) => new() { CheckUpdates = true, CountUpdateCheck = true, TestVersions = test };

    public static async Task Run(Action<string, bool, string> check)
    {
        // ---- 1. a marca do PC, lida dos ficheiros como na app
        var dir = Path.Combine(Path.GetTempPath(), "pickroute-aberta-dev-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var marker = Path.Combine(dir, "dev-pc");
        var legacy = Path.Combine(dir, "legacy-dev-pc");
        var tele = Path.Combine(dir, "telemetry.json");
        var cases = new (string Name, Action Setup, bool Dev)[]
        {
            ("PC de um utilizador (sem marca)", () => { }, false),
            ("PC com a marca dev-pc", () => File.WriteAllText(marker, ""), true),
            ("PC com a marca do nome antigo", () => { File.Delete(marker); File.WriteAllText(legacy, ""); }, true),
            ("instalação guardada como do programador (Mine)", () => { File.Delete(legacy); File.WriteAllText(tele, "{\"Id\":\"0123456789abcdef0123456789abcdef\",\"Mine\":true}"); }, true),
        };
        foreach (var (name, setup, dev) in cases)
        {
            setup();
            var devPc = Telemetry.DevPcMarked(marker, legacy, tele, devBuild: false);
            var w = new FakeWorker();
            var sent = await MainWindow.OpenSignal(On(), false, devPc, W, w);
            check($"Sinal de app aberta: {name}: " + (dev ? "não sai" : "sai um GET ao /v1/open"),
                devPc == dev && (dev ? !sent && w.Seen.Count == 0 : sent && w.Seen.SequenceEqual(new[] { "GET " + Updater.OpenUrl(W, false) })), string.Join(" | ", w.Seen));
        }

        // ---- 2. fora do PC do programador, o resto fica como estava: o canal das definições e os interruptores
        {
            var w = new FakeWorker();
            var sent = await MainWindow.OpenSignal(On(test: true), false, false, W, w);
            check("Sinal de app aberta: com Get test versions vai no canal de teste", sent && w.Seen.SequenceEqual(new[] { "GET " + Updater.OpenUrl(W, true) }), string.Join(" | ", w.Seen));
        }
        foreach (var (name, s, demo, worker) in new (string, Settings, bool, string?)[]
        {
            ("contagem desligada", new Settings { CheckUpdates = true, CountUpdateCheck = false }, false, W),
            ("procura desligada", new Settings { CheckUpdates = false, CountUpdateCheck = true }, false, W),
            ("demo", On(), true, W),
            ("sem Worker nesta build", On(), false, null),
        })
        {
            var w = new FakeWorker();
            var sent = await MainWindow.OpenSignal(s, demo, false, worker!, w);
            check($"Sinal de app aberta: {name}: não sai", !sent && w.Seen.Count == 0, string.Join(" | ", w.Seen));
        }
    }
}
