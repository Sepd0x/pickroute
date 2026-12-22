/// <summary>
/// A suite em partes (Partes.cs): nenhuma classe fica de fora nem corre duas vezes, a série fica junta, a ordem mantém-se, e uma parte
/// que falha, morre, prende ou não corre tudo conta como FALHA.
/// </summary>
static class PartesTests
{
    public static void Run(Action<string, bool, string> check)
    {
        const string prog = "ATests.Run(Check);\nif (Partes.Pedida(args)) goto partes;\n// um comentário\nBTests.Run(Check);\nif (args is [\"--c\"]) { CTests.Run(Check); return 1; }\n"
            + "await CTests.Run(Check, Env);\npartes:\nPaths.Ensure();\nsoltos:\nCheck(\"x\", true);\nif (Partes.Pedida(args)) return await Partes.Depois(args);\n"
            + "DTests.Run((n, ok, d) => Check(n, ok, d));\nBTests.RunMais(Check);\nNovaTests.Run(Check);\nreturn fails;\n";
        var lidas = Partes.Ler(prog);
        check("Partes: as chamadas do Program.cs, pela ordem, com as soltas no sítio delas",
            string.Join(" ", lidas.Select(c => c.Classe + "." + c.Metodo)) == "BTests.Run CTests.Run Program. DTests.Run BTests.RunMais NovaTests.Run", string.Join(" ", lidas.Select(c => c.Classe + "." + c.Metodo)));
        string Recusa(string emVezDaNova)
        {
            try { Partes.Ler(prog.Replace("NovaTests.Run(Check);", emVezDaNova)); return "aceitou"; } catch (InvalidOperationException ex) { return ex.Message; }
        }
        void Cala(string que, string texto, int linha = 14) => check("Partes: não se cala, diz a linha: " + que, Recusa(texto).Contains($"linha {linha}:"), Recusa(texto));
        Cala("uma verificação solta fora do sítio", "Check(\"solta\", 1 == 1);");
        Cala("um bloco { } com uma verificação", "{\n    Check(\"novo\", 1 == 2);\n}");
        Cala("um bloco { } numa só linha", "{ Check(\"novo\", 1 == 2); }");
        Cala("uma classe com espaços à esquerda", "    NovaTests.Run(Check);");
        Cala("um if (args pela negativa", "if (args is not [\"--x\"]) NovaTests.Run(Check);");
        Cala("um if (args que apanha a corrida sem opções", "if (args is []) { NovaTests.Run(Check); }");
        Cala("um else de um filtro", "if (args is [\"--x\"]) { return 1; } else { NovaTests.Run(Check); }");
        Cala("uma chamada a seguir a um filtro, na mesma linha", "if (args is [\"--x\"]) return 1; NovaTests.Run(Check);");
        Cala("um else depois do bloco de um filtro", "if (args is [\"--x\"])\n{\n    return 1;\n}\nelse NovaTests.Run(Check);", 18);
        Cala("uma chamada a seguir a uma peça do arranque", "Paths.Ensure(); NovaTests.Run(Check);");
        check("Partes: os filtros que a suite usa leem-se, em linha e em bloco", Recusa("if (args is [\"--x\", var y]) { NovaTests.Run(Check); return $\"{y}\" == \"\" ? 0 : 1; }\n"
            + "if (args is [\"--x\"] or [\"--z\"]) return 1;   // nota\nif (args is [\"--x\"])\n{\n    NovaTests.Run(Check);\n\n    return 1;\n}\nvoid Env(string name, bool ok, string detail = \"\")\n{\n    Check(name, ok);\n}") == "aceitou", "");

        // A segunda rede: o que o Tests.dll tem contra o que correu, sem o leitor do Program.cs
        var codigo = new Dictionary<string, string> { ["ATests"] = "static void Run(x)\n{\n  FilhaTests.Run(check);\n  // SoltaTests.Run(check);\n  RunMais(check);\n}\nstatic void RunMais(x)", ["OutraTests"] = "SoltaTests.Run(check);\nstatic void RunMais(x)" };
        var rede = Partes.PorCorrer(new[] { "ATests.Run", "ATests.RunMais", "ErrosPorCorrigirTests.Run", "FilhaTests.Run", "OutraTests.Run", "OutraTests.RunMais", "SoltaTests.Run" }, new[] { "ATests.Run" }, c => codigo.GetValueOrDefault(c));
        check("Partes: a segunda rede dá pela classe e pelo método que ninguém correu, e aceita os que outra classe chama", string.Join(" ", rede) == "OutraTests.Run OutraTests.RunMais SoltaTests.Run", string.Join(" ", rede));

        // Uma classe nova, sem tempo medido, entra sozinha; a que toca no PC fica em série na parte 1
        var fontes = new Dictionary<string, string> { ["DTests"] = "x\n  using var p = new NamedPipeServerStream(nome);\n" };
        var tempos = Partes.LerTempos("# nota\nBTests 30.5\nCTests 20\nDTests 3\n");
        var unidades = Partes.Unidades(lidas, tempos, c => fontes.GetValueOrDefault(c, "var x = 1;"));
        var plano = Partes.Repartir(unidades, 3);
        string Nomes(int p) => string.Join(" ", plano[p].Select(u => u.Nome));
        check("Partes: cada classe numa só parte, e a classe nova também", plano.SelectMany(p => p).Select(u => u.Nome).Order().SequenceEqual(new[] { "BTests", "CTests", "DTests", "NovaTests", "Program" }), $"{Nomes(0)} | {Nomes(1)} | {Nomes(2)}");
        check("Partes: as soltas e a que abre um pipe ficam na parte 1", Nomes(0).StartsWith("Program DTests") && unidades.Single(u => u.Nome == "BTests").Chamadas.Count == 2, Nomes(0));
        check("Partes: o que toca no PC vai em série; um comentário ou uma procura no código não", Partes.Serie("  var l = new TcpListener(a, 0);") && Partes.Serie(null)
            && !Partes.Serie("// new TcpListener(a, 0)\n check(\"a\", src.Contains(\"new TcpListener(\"));"), "");

        // O plano a sério desta build
        var chamadas = Partes.Ler(System.IO.File.ReadAllText(System.IO.Path.Combine(SecurityTests.Repo(), "tests", "Program.cs")).Replace("\r\n", "\n"));
        var real = Partes.Plano(4);
        check("Partes: o plano desta suite leva todas as chamadas, uma vez cada",
            real.SelectMany(p => p).SelectMany(u => u.Chamadas).Select(c => c.Linha).Order().SequenceEqual(chamadas.Select(c => c.Linha)), $"{real.Sum(p => p.Count)} classes, {chamadas.Count} chamadas");
        var semMetodo = chamadas.Where(c => c.Metodo != "").Select(c => { try { Partes.Achar(c); return null; } catch (InvalidOperationException ex) { return ex.Message; } }).Where(x => x != null).ToList();
        check("Partes: sabem chamar todas as classes do Program.cs", semMetodo.Count == 0, string.Join(" | ", semMetodo));
        var todos = Partes.ComVerificacoes();
        var pedidos = chamadas.Where(c => c.Metodo != "").Select(c => c.Classe + "." + c.Metodo).ToList();
        var faltam = Partes.PorCorrer(todos, pedidos, Partes.FonteDaClasse);
        check("Partes: nenhuma classe com verificações fica por correr nesta suite", todos.Count > 200 && faltam.Count == 0, $"{todos.Count} no Tests.dll; por correr: {string.Join(" ", faltam)}");
        check("Partes: sem uma delas, a segunda rede dá por ela", Partes.PorCorrer(todos, pedidos.Where(p => p != "CenariosReaisTests.Run"), Partes.FonteDaClasse).SequenceEqual(new[] { "CenariosReaisTests.Run" }), "");
        check("Partes: dentro de cada parte fica a ordem do Program.cs", real.All(p => p.Select(u => u.Chamadas[0].Linha).SequenceEqual(p.Select(u => u.Chamadas[0].Linha).Order())), "");
        check("Partes: a série está toda na parte 1", real.Skip(1).SelectMany(p => p).All(u => !u.Serie) && real[0].Any(u => u.Nome == "IdleConquistasTests"), "");

        // O veredicto de uma parte
        var minhas = unidades.Where(u => u.Nome is "BTests" or "CTests").ToList();
        (int Falhas, int Saltos, List<string> Erros) J(string log, int? codigo) => Partes.Julgar(log, 2, 3, codigo, minhas, new());
        const string bom = "OK   a\r\nSALTO b (depende do PC)\r\nUNIDADE BTests 1.00\r\nUNIDADE CTests 2.00\r\n";
        check("Partes: uma parte inteira passa, com os saltos contados", J(bom + "PARTE 2/3 FIM 0\r\n", 0) is { Falhas: 0, Saltos: 1, Erros.Count: 0 }, "");
        check("Partes: uma FALHA conta, sem erro da parte", J("FALHA x\n" + bom + "PARTE 2/3 FIM 1\n", 1) is { Falhas: 1, Erros.Count: 0 }, "");
        check("Partes: morta a meio é erro, mesmo sem FALHA no log", J("OK   a\nUNIDADE BTests 1.00\n", -1).Erros.Count == 2 && J(bom, 0).Erros.Count == 1, "");
        check("Partes: acabar com uma classe por correr é erro", J("UNIDADE BTests 1.00\nPARTE 2/3 FIM 0\n", 0).Erros is [var falta] && falta.Contains("CTests"), "");
        check("Partes: um código de saída que não bate certo com o log é erro", J(bom + "PARTE 2/3 FIM 0\n", 3).Erros.Count == 1 && J(bom + "PARTE 2/3 FIM 2\n", 2).Erros.Count == 1, "");
    }
}
