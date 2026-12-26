#nullable enable
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using SRT.Core;

// Uma versão que se instala sem clique (UpdateAuto): as travas, uma a uma. Na dúvida nunca instala.
static class AtualizarSozinhaTests
{
    public static void Run(Action<string, bool, string> check)
    {
        VinteEQuatroHoras(check);
    }

    // ------------------------------------------------------------ 24 horas depois de sair, pela hora do GitHub

    /// <summary>O GitHub com uma resposta da lista de releases e a hora dele.</summary>
    sealed class Lista(string json, DateTimeOffset? hora) : HttpMessageHandler
    {
        public readonly List<string> Pedidos = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Pedidos.Add(req.RequestUri!.AbsoluteUri);
            var r = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = req, Content = new StringContent(json, Encoding.UTF8, "application/json") };
            r.Headers.Date = hora;
            return Task.FromResult(r);
        }
    }

    static readonly DateTimeOffset Saiu = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    /// <summary>Uma release como a API a dá. As datas a null ficam de fora.</summary>
    internal static string Release(string versao, DateTimeOffset? publicada, DateTimeOffset? mexida = null, DateTimeOffset? exe = null, DateTimeOffset? sha = null, DateTimeOffset? sig = null, bool teste = false)
    {
        static string D(string campo, DateTimeOffset? t) => t is { } v ? $",\"{campo}\":\"{v.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}\"" : "";
        string F(string nome, DateTimeOffset? t) => $"{{\"name\":\"{nome}\",\"browser_download_url\":\"https://github.com/{Updater.Repo}/releases/download/v{versao}/{nome}\",\"size\":10{D("updated_at", t)}}}";
        return $"{{\"tag_name\":\"v{versao}\",\"draft\":false,\"prerelease\":{(teste ? "true" : "false")}{D("published_at", publicada)}{D("updated_at", mexida)},"
            + $"\"assets\":[{F("Pickroute.exe", exe ?? publicada)},{F("Pickroute.exe.sha256", sha ?? publicada)},{F("Pickroute.exe.sha256.sig", sig ?? publicada)}]}}";
    }

    static void VinteEQuatroHoras(Action<string, bool, string> check)
    {
        void V(string nome, bool quer, string release, DateTimeOffset? hora)
        {
            var r = Updater.LatestFromApi(false, new Lista("[" + release + "]", hora)).GetAwaiter().GetResult();
            check("24 h: " + nome, r != null && UpdateAuto.OldEnough(r) == quer, $"desde {r?.Since:u}, agora {r?.AnsweredAt:u}");
        }
        V("23 h 59 depois de sair, não", false, Release("1.3.0", Saiu), Saiu.AddHours(24).AddMinutes(-1));
        V("24 h depois, sim", true, Release("1.3.0", Saiu), Saiu.AddHours(24));
        V("dias depois, sim", true, Release("1.3.0", Saiu), Saiu.AddDays(9));
        V("a hora do GitHub antes de ter saído (não faz sentido), não", false, Release("1.3.0", Saiu), Saiu.AddDays(-3));
        V("sem a hora do GitHub, não", false, Release("1.3.0", Saiu), null);
        V("sem a data em que saiu, não", false, Release("1.3.0", null, exe: Saiu, sha: Saiu, sig: Saiu), Saiu.AddDays(9));
        V("passou de teste a estável há uma hora, não, mesmo publicada há dias", false, Release("1.3.0", Saiu, mexida: Saiu.AddDays(5)), Saiu.AddDays(5).AddHours(1));
        V("e um dia depois disso, sim", true, Release("1.3.0", Saiu, mexida: Saiu.AddDays(5)), Saiu.AddDays(6));
        V("com o exe trocado há uma hora, não", false, Release("1.3.0", Saiu, mexida: Saiu, exe: Saiu.AddDays(5)), Saiu.AddDays(5).AddHours(1));
        V("com o .sha256 trocado há uma hora, não", false, Release("1.3.0", Saiu, mexida: Saiu, sha: Saiu.AddDays(5)), Saiu.AddDays(5).AddHours(1));
        V("com a assinatura trocada há uma hora, não", false, Release("1.3.0", Saiu, mexida: Saiu, sig: Saiu.AddDays(5)), Saiu.AddDays(5).AddHours(1));
        V("um ficheiro sem data, não", false, Release("1.3.0", Saiu).Replace($"\"size\":10,\"updated_at\":\"{Saiu.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}\"}}]", "\"size\":10}]"), Saiu.AddDays(9));
        check("24 h: só com o nome da versão (o redirect e o nosso servidor não dão datas), não", !UpdateAuto.OldEnough(Updater.FromTag("v9.9.9")) && !UpdateAuto.OldEnough(null!), "");
        // A hora do PC não entra: a mesma resposta, lida hoje, dá o mesmo daqui a um ano
        var cedo = new Lista("[" + Release("1.3.0", Saiu) + "]", Saiu.AddHours(2));
        var r2 = Updater.LatestFromApi(false, cedo).GetAwaiter().GetResult();
        check("24 h: diz quanto falta, para não voltar a perguntar antes", UpdateAuto.Wait(r2) == TimeSpan.FromHours(22) && cedo.Pedidos.Count == 1, $"{UpdateAuto.Wait(r2)}");
    }
}
