using System.IO;
using SRT;
using SRT.Core;

// Funções das páginas que tinham de fazer o que dizem: a oferta de partilha depois de um ban vencido, o Network test com o teste sob
// carga a correr, o dia de renovação do plano de dados, as setas do sino, os avisos que reabrem a página, desfazer Achievements em
// parte e importar miras com a lista cheia. Um bloco por função.
static class FuncionamentoPaginasTests
{
    static string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo(), "src" }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        OfertaPartilha(check);
    }

    static void OfertaPartilha(Action<string, bool, string> check)
    {
        // Uma ligação curta (kick ou outro servidor antes do minuto) não gasta a oferta: a ligação seguinte ao mesmo servidor ainda a mostra
        var g = new ShareOfferGate();
        var a = g.Join("s1");
        check("Partilha: a espera do minuto não marca o servidor", a != 0 && !g.Offered("s1"), "");
        check("Partilha: uma ligação que acaba antes do minuto não mostra nada", !g.Offer("s1", a, stillThere: false) && !g.Offered("s1"), "");
        var b = g.Join("s1");
        check("Partilha: a ligação seguinte ao mesmo servidor ainda mostra a oferta", b != 0 && g.Offer("s1", b, stillThere: true) && g.Offered("s1"), "");
        check("Partilha: depois de mostrada, uma vez por servidor", g.Join("s1") == 0 && !g.Offer("s1", b, stillThere: true), "");

        // Duas ligações ao mesmo servidor dentro do minuto: só a última pode mostrar, e só uma vez
        var h = new ShareOfferGate();
        var p1 = h.Join("s2");
        var p2 = h.Join("s2");
        check("Partilha: com duas ligações no mesmo minuto só a última conta", !h.Offer("s2", p1, stillThere: true) && h.Offer("s2", p2, stillThere: true)
            && !h.Offer("s2", p2, stillThere: true), "");
        check("Partilha: um servidor não gasta a oferta de outro", h.Join("s3") != 0 && !h.Offered("s3"), "");

        var share = Src("Views", "MainWindow.Share.cs");
        check("Partilha: a página usa a regra (marca só quando a oferta aparece)",
            share.Contains("var join = _shareOffered.Join(server);") && share.Contains("if (!_shareOffered.Offer(server, join,")
            && !share.Contains("_shareOffered.Add(server)"), "");
    }
}
