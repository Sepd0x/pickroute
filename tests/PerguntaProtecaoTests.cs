#nullable enable
using SRT;

// 1.2.4: sair de No phone pergunta "Turn on protection now?" depois de as regras mudarem (uns segundos). Uma pergunta que abriu
// entretanto (o Restart Steam? de uma conta nova, uma oferta) era fechada com um "não"; agora é respondida primeiro.
static class PerguntaProtecaoTests
{
    public static void Run(Action<string, bool, string> check) =>
        PerguntaDepoisDaEsperaTests.EsperaPelaAberta("Sair de No phone", "Turn on protection now?", check,
            w => (Task<bool>)PerguntaDepoisDaEsperaTests.Call(w, "AskTurnOnAfterNoPhone")!);
}
