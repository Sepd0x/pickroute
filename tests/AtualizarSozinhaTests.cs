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
        RedeDeCasa(check);
        Links(check);
    }

    // ------------------------------------------------------------ Um link no lugar do exe

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, byte[] dentro, int nDentro, IntPtr fora, int nFora, out int n, IntPtr o);

    /// <summary>
    /// Faz do ficheiro um ponto de desvio, o que um link simbólico é para o Windows. Criar um link simbólico pede admin ou o modo de
    /// programador; um ponto de desvio com uma etiqueta própria não, e para a app é o mesmo (FileAttributes.ReparsePoint).
    /// </summary>
    static void FazLink(string f)
    {
        if (!File.Exists(f)) File.WriteAllText(f, "");
        using var h = File.OpenHandle(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        var b = new byte[8 + 16 + 4];
        BitConverter.GetBytes(0x00000777u).CopyTo(b, 0);   // uma etiqueta que não é da Microsoft
        BitConverter.GetBytes((ushort)4).CopyTo(b, 4);     // 4 bytes de dados, depois do GUID
        new Guid("5b2f0a7e-6c1d-4d0e-9a35-0d6f3f1c7a21").ToByteArray().CopyTo(b, 8);
        if (!DeviceIoControl(h, 0x000900A4, b, b.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))   // FSCTL_SET_REPARSE_POINT
            throw new System.ComponentModel.Win32Exception();
    }

    static void Links(Action<string, bool, string> check)
    {
        var dir = Directory.CreateTempSubdirectory("links-").FullName;
        string app = Path.Combine(dir, "Pickroute.exe"), novo = Path.Combine(dir, "Pickroute.new.exe"), velho = app + ".old", parte = novo + ".part";
        var arranques = 0;
        Updater.InstallSteps Passos(Action? aMeio = null) => new(_ => 0, [], _ => { }, (_, _) => { }, () => arranques++, (_, _) => { aMeio?.Invoke(); return true; });
        void Comeca() { foreach (var f in Directory.GetFiles(dir)) File.Delete(f); File.WriteAllText(app, "a versão antiga"); arranques = 0; }
        bool Intacta() => !Paths.IsLink(app) && File.ReadAllText(app) == "a versão antiga" && arranques == 0;
        try
        {
            Comeca();
            FazLink(novo);
            check("Links: o do teste é um para a app", Paths.IsLink(novo) && !Paths.IsLink(app), "");
            check("Links: um link no lugar do exe guardado não passa, e não rebenta", Erro(() => { if (Updater.KeptMatches(novo, "x").GetAwaiter().GetResult()) throw new Exception("passou"); }) == null, "");
            var e = Erro(() => Updater.InstallAt(app, novo, velho, new string('a', 64), Passos()));
            check("Links: um link no lugar do exe descarregado não se instala, e conta como não verificado", UpdateFailure.Of(e!) == UpdateFailKind.NotVerified && Intacta(), e?.ToString() ?? "sem erro");

            Comeca();
            File.WriteAllText(novo, "a versão nova");
            var sha = Updater.Sha256Of(novo);
            e = Erro(() => Updater.InstallAt(app, novo, velho, sha, Passos(() => { File.Delete(novo); FazLink(novo); })));
            check("Links: posto lá depois da verificação, com a troca a começar, também não, e a app antiga volta", UpdateFailure.Of(e!) == UpdateFailKind.NotVerified && Intacta(), e?.ToString() ?? "sem erro");

            // Na descarga: o link sai e escreve-se um ficheiro novo, nunca através dele
            Comeca();
            FazLink(parte);
            var alvo = Path.Combine(dir, "alvo.txt");
            File.WriteAllText(alvo, "não mexer");
            e = Erro(() => Updater.Download(Sha256ErradoTests.Certa, null, default, new Sha256ErradoTests.GitHub("um exe trocado"), novo).GetAwaiter().GetResult());
            check("Links: um link à espera da descarga é tirado e a descarga segue num ficheiro novo (aqui recusada só pelo SHA-256)",
                e is InvalidDataException && e.Message.Contains("SHA-256") && !File.Exists(parte) && !File.Exists(novo) && File.ReadAllText(alvo) == "não mexer", e?.ToString() ?? "sem erro");
            // E com um link simbólico a sério, onde este Windows deixa fazer um: o alvo fica como estava
            if (Erro(() => File.CreateSymbolicLink(parte, alvo)) == null)
            {
                e = Erro(() => Updater.Download(Sha256ErradoTests.Certa, null, default, new Sha256ErradoTests.GitHub("um exe trocado"), novo).GetAwaiter().GetResult());
                check("Links: a descarga não escreve no alvo de um link simbólico", e is InvalidDataException && File.ReadAllText(alvo) == "não mexer", File.ReadAllText(alvo));
            }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ------------------------------------------------------------ Só pela internet de casa, sem limite

    static Adapter Placa(int i, bool telemovel = false, bool vpn = false, bool wifi = false) => new() { Index = i, Name = "placa " + i, Up = true, LocalIp = "192.0.2." + i, Gateway = "192.0.2.1", IsPhone = telemovel, IsVpn = vpn, IsWifi = wifi };

    static GuardReport Rede(int saida, int telemovel = -1, bool tudoPeloTelemovel = false, params Adapter[] placas) =>
        new() { Adapters = placas.ToList(), PcDefaultIndex = saida, PhoneIndex = telemovel, PcDefaultIsEgress = tudoPeloTelemovel };

    static void RedeDeCasa(Action<string, bool, string> check)
    {
        void R(string nome, bool quer, GuardReport? rep, int agora, uint? custo) =>
            check("Rede de casa: " + nome, HomeNet.Ok(rep!, agora, custo) == quer, $"{agora} custo {custo?.ToString("x") ?? "?"}");
        var casa = Placa(5);
        var tel = Placa(9, telemovel: true);
        R("o cabo de casa, sem limite, sim", true, Rede(5, placas: casa), 5, 1);
        R("com o telemóvel ligado para os jogos, o PC continua por casa, sim", true, Rede(5, 9, placas: [casa, tel]), 5, 1);
        // Tudo o que o Windows pode dizer além de "sem limite" (NLM_CONNECTION_COST), e não saber
        foreach (var c in new uint?[] { null, 0, 2, 4, 0x10001, 0x20001, 0x40001, 0x80001, 0x10002, 3 })
            R($"custo {c?.ToString("x") ?? "desconhecido"}, não", false, Rede(5, placas: casa), 5, c);
        R("o PC sai pelo telemóvel por USB (o Windows não o dá como limitado), não", false, Rede(9, 9, placas: [casa, tel]), 9, 1);
        R("nem se a app ainda não o escolheu", false, Rede(9, placas: tel), 9, 1);
        R("o PC inteiro pelo telemóvel (Whole PC), não", false, Rede(5, -1, true, casa), 5, 1);
        R("pelo hotspot do telemóvel escolhido na app (um Wi-Fi), não", false, Rede(7, 7, placas: Placa(7, wifi: true)), 7, 1);
        R("a rede mudou desde a última verificação, não", false, Rede(5, 9, placas: [casa, tel]), 9, 1);
        R("sem verificação nenhuma, não", false, null, 5, 1);
        R("sem saída para a internet, não", false, Rede(-1, placas: casa), -1, 1);
        R("por uma placa que a app não conhece, não", false, Rede(12, placas: casa), 12, 1);
        R("por uma VPN, sem telemóvel, sim", true, Rede(3, placas: [Placa(3, vpn: true), casa]), 3, 1);
        R("por uma VPN com um telemóvel ligado (não se sabe por onde sai), não", false, Rede(3, placas: [Placa(3, vpn: true), casa, tel]), 3, 1);
        R("por uma VPN com o hotspot do telemóvel escolhido, não", false, Rede(3, 7, placas: [Placa(3, vpn: true), Placa(7, wifi: true)]), 3, 1);

        // O que o Windows responde neste PC: só se lê; não se sabe o quê, mas nunca rebenta
        check("Rede de casa: a pergunta ao Windows responde ou diz que não sabe", Erro(() => HomeNet.Cost()) == null, (HomeNet.Cost()?.ToString("x") ?? "não sabe"));

        // A meio da descarga
        var tique = TimeSpan.FromMilliseconds(5);
        var perguntas = 0;
        var parado = false;
        Task<int> SemFim(CancellationToken ct) => Task.Delay(Timeout.Infinite, ct).ContinueWith(t => { parado = t.IsCanceled; ct.ThrowIfCancellationRequested(); return 1; }, TaskScheduler.Default);
        var saiu = Erro(() => HomeNet.While(() => Task.FromResult(++perguntas < 3), tique, SemFim).WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult());
        check("Rede de casa: a descarga pára a meio quando a rede deixa de servir", saiu is OperationCanceledException && parado && perguntas == 3, $"{saiu?.GetType().Name} {perguntas}");
        var comecou = false;
        saiu = Erro(() => HomeNet.While(() => Task.FromResult(false), tique, ct => { comecou = true; return Task.FromResult(1); }).GetAwaiter().GetResult());
        check("Rede de casa: se já não serve, nem começa", saiu is OperationCanceledException && !comecou, "");
        saiu = Erro(() => HomeNet.While(() => throw new InvalidOperationException("x"), tique, ct => { comecou = true; return Task.FromResult(1); }).GetAwaiter().GetResult());
        check("Rede de casa: sem conseguir perguntar, também não", saiu is OperationCanceledException && !comecou, "");
        var n = 0;
        saiu = Erro(() => HomeNet.While(() => Task.FromResult(++n == 1), tique, ct => Task.FromResult(1)).GetAwaiter().GetResult());
        check("Rede de casa: mudou mesmo no fim, o que chegou não conta", saiu is OperationCanceledException, "");
        check("Rede de casa: sempre em casa, a descarga chega ao fim", HomeNet.While(() => Task.FromResult(true), tique, async ct => { await Task.Delay(30, ct); return 7; }).GetAwaiter().GetResult() == 7, "");

        // A descarga verdadeira, parada a meio: não fica cá o que já tinha chegado
        var dir = Directory.CreateTempSubdirectory("rede-casa-").FullName;
        try
        {
            var novo = Path.Combine(dir, "Pickroute.new.exe");
            var vezes = 0;
            saiu = Erro(() => HomeNet.While(() => Task.FromResult(++vezes < 6), TimeSpan.FromMilliseconds(100), ct => Updater.Download(Sha256ErradoTests.Certa, null, ct, new Lento(), novo))
                .WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult());
            check("Rede de casa: uma descarga parada a meio não deixa nada na pasta", saiu is OperationCanceledException && Lento.Bytes > 0 && Directory.GetFiles(dir).Length == 0,
                $"{saiu?.GetType().Name} {Lento.Bytes} bytes, {string.Join(", ", Directory.GetFiles(dir))}");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>Os ficheiros verdadeiros da 1.2.5, com um exe que nunca mais acaba de chegar.</summary>
    sealed class Lento : HttpMessageHandler
    {
        public static int Bytes;
        sealed class Pinga : Stream
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken ct = default) { await Task.Delay(10, ct); b.Span[0] = 1; Bytes++; return 1; }
            public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = req,
            Content = Sha256ErradoTests.Pequeno(req.RequestUri!.AbsoluteUri) is { } p ? new ByteArrayContent(p) : new StreamContent(new Pinga()),
        });
    }

    static Exception? Erro(Action a) { try { a(); return null; } catch (Exception ex) { return ex; } }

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
