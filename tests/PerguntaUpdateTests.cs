#nullable enable
using SRT;
using SRT.Core;

// 1.2.4: o Update pergunta depois de esperar até 20 s pelo GitHub. Uma pergunta que abriu entretanto (o Restart Steam? de uma conta
// nova, uma oferta) era fechada com um "não"; agora é respondida primeiro e o Update pergunta a seguir.
static class PerguntaUpdateTests
{
    public static void Run(Action<string, bool, string> check) =>
        PerguntaDepoisDaEsperaTests.EsperaPelaAberta("Update depois do GitHub", "Update Pickroute", check,
            w => (Task<bool>)PerguntaDepoisDaEsperaTests.Call(w, "AskUpdate", Updater.FromTag("v99.0.0"), "")!);
}
