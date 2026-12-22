#nullable enable
using System.IO;
using SRT;
using SRT.Core;

// O .NET dá às vezes um erro sem mensagem nenhuma (uma parte da app que não carregou): o Log ficava com linhas [Error] em branco e a
// janela dizia "That didn't work: ?". Agora diz-se sempre o tipo do erro e, se houver, o nome do ficheiro.
static class ErroSemMensagemTests
{
    sealed class SemMensagem(Exception? dentro = null) : Exception("x", dentro) { public override string Message => ""; }

    public static void Run(Action<string, bool, string> check)
    {
        void Diz(string nome, Exception? ex, string quer) => check("Erro sem mensagem: " + nome, ErrorWords.Of(ex!) == quer, ErrorWords.Of(ex!));

        Diz("uma assembly que não carregou diz o nome dela, sem a versão",
            new FileNotFoundException("", "System.Private.Windows.Core, Version=10.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089"), "FileNotFoundException: System.Private.Windows.Core");
        Diz("um ficheiro diz o nome sem a pasta", new FileLoadException("", @"C:\Users\Exemplo\coisa.dll"), "FileLoadException: coisa.dll");
        Diz("sem ficheiro diz o tipo", new FileNotFoundException("", (string?)null), "FileNotFoundException");
        Diz("outro erro diz o tipo", new SemMensagem(), "SemMensagem");
        Diz("só espaços conta como nada", new InvalidOperationException("  \r\n "), "InvalidOperationException");
        Diz("vale o erro do fundo", new InvalidOperationException("por fora", new FileNotFoundException("", "a.dll")), "FileNotFoundException: a.dll");
        Diz("com mensagem fica como era", new InvalidOperationException("por fora", new IOException("Access denied")), "Access denied");
        Diz("sem erro nenhum não rebenta", null, "unknown error");

        foreach (var vazio in new[] { "", "  ", null })
            check("Erro sem mensagem: a janela nunca diz só um ponto de interrogação", !MainWindow.ErrorText(vazio!).Contains('?') && MainWindow.ErrorText(vazio!).Contains("error"), MainWindow.ErrorText(vazio!));
        check("Erro sem mensagem: a janela diz que parte faltou", MainWindow.ErrorText(ErrorWords.Of(new FileNotFoundException("", "System.Private.Windows.Core, Version=10.0.0.0")))
            == "That didn't work: FileNotFoundException: System.Private.Windows.Core. The Log has the details.", "");
    }
}
