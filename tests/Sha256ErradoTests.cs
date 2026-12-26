#nullable enable
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using SRT.Core;

// Um exe trocado com o .sha256 e a assinatura verdadeiros da 1.2.5 (os que estão no GitHub): nunca se instala, seja trocado na descarga,
// entre a descarga e a troca, ou já durante a troca. A app antiga fica como estava e a tentativa seguinte não aceita o ficheiro trocado.
static class Sha256ErradoTests
{
    const string Sha = "184bf3c4a7ce27b8bafe1f33ce9a494449b1e13932ffb19dc9058ebeca23937e";
    const string Assinatura = "MEUCIQCJsPPY2O8/EoleYVB2/gFdOQ54w27woOhwBEoZuXQ6CgIgMdX4I0p0Q4kfx/oLTQzwVqQyN9J9ww8PC0SaXv1h6E0=";
    static readonly byte[] FicheiroSha = Encoding.UTF8.GetBytes(Sha + "  Pickroute.exe\n");
    internal static readonly Updater.Release Certa = Updater.FromTag("v1.2.5");

    /// <summary>O .sha256 e a assinatura verdadeiros da 1.2.5; null para o exe.</summary>
    internal static byte[]? Pequeno(string url) => url == Certa.ShaUrl ? FicheiroSha : url == Certa.SigUrl ? Encoding.UTF8.GetBytes(Assinatura) : null;

    /// <summary>O GitHub com os ficheiros verdadeiros da 1.2.5, menos o exe, que é outro.</summary>
    internal sealed class GitHub(string exe) : HttpMessageHandler
    {
        public int Exes;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var url = req.RequestUri!.AbsoluteUri;
            if (url == Certa.ExeUrl) Exes++;
            var corpo = url == Certa.ShaUrl ? FicheiroSha : url == Certa.SigUrl ? Encoding.UTF8.GetBytes(Assinatura) : url == Certa.ExeUrl ? Encoding.UTF8.GetBytes(exe) : null;
            return Task.FromResult(corpo == null ? new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = req }
                : new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = req, Content = new ByteArrayContent(corpo) });
        }
    }

    public static void Run(Action<string, bool, string> check)
    {
        var dir = Directory.CreateTempSubdirectory("sha-errado-").FullName;
        string app = Path.Combine(dir, "Pickroute.exe"), novo = Path.Combine(dir, "Pickroute.new.exe"), velho = app + ".old";
        var arranques = 0;
        Updater.InstallSteps Passos(Action? aMeio = null) => new(_ => 0, [], _ => { }, (_, _) => { }, () => arranques++, (_, _) => { aMeio?.Invoke(); return true; });
        void Comeca(string? descarregado)
        {
            foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
            File.WriteAllText(app, "a versão antiga");
            if (descarregado != null) File.WriteAllText(novo, descarregado);
            arranques = 0;
        }
        bool Intacta() => File.ReadAllText(app) == "a versão antiga" && !File.Exists(velho) && arranques == 0;
        string Pasta() => string.Join(", ", Directory.GetFiles(dir).Select(f => Path.GetFileName(f) + "=" + File.ReadAllText(f)));
        // A tentativa seguinte: o que a app pergunta antes de instalar um ficheiro que já cá está
        string? Seguinte() => Updater.CheckKept(Certa, default, new GitHub("um exe trocado"), novo).GetAwaiter().GetResult();
        try
        {
            check("SHA-256 errado: o .sha256 e a assinatura do teste são os verdadeiros da 1.2.5", Updater.SignedByProject("1.2.5", FicheiroSha, Assinatura) && Updater.ParseSha256(Encoding.UTF8.GetString(FicheiroSha)) == Sha, "");

            // ---- Trocado na descarga
            Comeca(null);
            var github = new GitHub("um exe trocado");
            var e = Erro(() => Updater.Download(Certa, null, default, github, novo).GetAwaiter().GetResult());
            check("SHA-256 errado: um exe trocado na descarga é recusado, e diz-se que não passou a verificação", github.Exes == 1 && e is InvalidDataException && UpdateFailure.Of(e) == UpdateFailKind.NotVerified, e?.ToString() ?? "sem erro");
            check("SHA-256 errado: na descarga, não fica cá nada do exe trocado e a app antiga está como estava", Intacta() && Directory.GetFiles(dir).Length == 1, Pasta());
            check("SHA-256 errado: a tentativa seguinte também não o aceita", Seguinte() == null, "");

            // ---- Trocado entre a descarga e a troca
            Comeca("um exe trocado");
            e = Erro(() => Updater.InstallAt(app, novo, velho, Sha, Passos()));
            check("SHA-256 errado: um exe trocado depois da descarga não se instala nem arranca, e a app antiga fica", e is InvalidDataException && UpdateFailure.Of(e) == UpdateFailKind.NotVerified && Intacta(), $"{e?.Message ?? "sem erro"} {Pasta()}");
            check("SHA-256 errado: e a tentativa seguinte não aceita o que lá ficou", Seguinte() == null, Pasta());

            // ---- Trocado já depois da primeira verificação, com a troca a começar
            Comeca("a versão nova");
            var certo = Updater.Sha256Of(novo);
            e = Erro(() => Updater.InstallAt(app, novo, velho, certo, Passos(() => File.WriteAllText(novo, "um exe trocado"))));
            check("SHA-256 errado: trocado a meio da troca não arranca, e a app antiga volta ao seu nome", e is InvalidDataException && UpdateFailure.Of(e) == UpdateFailKind.NotVerified && Intacta(), $"{e?.Message ?? "sem erro"} {Pasta()}");
            check("SHA-256 errado: e o que ficou não passa na tentativa seguinte", Seguinte() == null && !Updater.KeptMatches(novo, certo).GetAwaiter().GetResult(), Pasta());

            // O mesmo caminho com o ficheiro certo instala: as recusas acima são pelo SHA-256
            Comeca("a versão nova");
            Updater.InstallAt(app, novo, velho, Updater.Sha256Of(novo), Passos());
            check("SHA-256 errado: com o ficheiro certo, o mesmo caminho instala e arranca", File.ReadAllText(app) == "a versão nova" && arranques == 1, Pasta());
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static Exception? Erro(Action a) { try { a(); return null; } catch (Exception ex) { return ex; } }
}
