#nullable enable
using SRT;

// 1.2.4: o Phone setup pergunta "Phone hotspot" depois de ler o Wi-Fi outra vez. Uma pergunta que abriu entretanto (o Restart Steam?
// de uma conta nova, uma oferta) era fechada com um "não"; agora é respondida primeiro.
static class PerguntaHotspotTests
{
    public static void Run(Action<string, bool, string> check) =>
        PerguntaDepoisDaEsperaTests.EsperaPelaAberta("Hotspot do Phone setup", "Phone hotspot", check,
            w => (Task<bool>)PerguntaDepoisDaEsperaTests.Call(w, "AskHotspot", "Rede-Teste")!);
}
