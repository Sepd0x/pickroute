using System.IO;
using System.Text.RegularExpressions;
using SRT;

// Um comando, um nome em todo o lado: Change IP, Change IP & rejoin, Next account; e os textos repetidos com o mesmo nome.
static class NomesFixosTests
{
    static string[] Langs => LocTests.Translated;

    public static void Run(Action<string, bool, string> check)
    {
        var repo = SecurityTests.Repo();
        var src = Path.Combine(repo, "src");
        var files = Directory.GetFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains(Path.DirectorySeparatorChar + "Privado" + Path.DirectorySeparatorChar)
                        && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .ToDictionary(f => Path.GetRelativePath(repo, f), f => File.ReadAllText(f).Replace("&amp;", "&"));

        // os nomes antigos dos comandos não aparecem em lado nenhum (nem nos comentários)
        foreach (var old in new[] { "New IP + next account", "Change IP and rejoin", "Switch and rejoin", "Settings for this page", "Allow all (block off)" })
        {
            var hits = files.Where(kv => kv.Value.Contains(old)).Select(kv => kv.Key).ToList();
            check($"Nomes fixos: \"{old}\" já não está no código", hits.Count == 0, string.Join(" | ", hits));
        }
        // os textos que mudaram de nome: o literal antigo (o nome de um botão, de um grupo ou de um estado) saiu
        foreach (var old in new[] { "Set up the phone", "Gets sync", "Left out", "Remove the app", "Unprotected", "Not protected yet" })
        {
            var lit = "\"" + old + "\"";
            var hits = files.Where(kv => kv.Value.Contains(lit) || kv.Value.Contains("Loc.T(\"" + old + ":")).Select(kv => kv.Key).ToList();
            check($"Nomes fixos: o texto \"{old}\" saiu", hits.Count == 0, string.Join(" | ", hits));
        }

        // as traduções não guardam chaves com os nomes antigos
        var oldKey = new Regex(@"New IP \+ next account|Change IP and rejoin|Switch and rejoin|Settings for this page|Allow all \(block off\)|^(Set up the phone|Gets sync|Left out|Left out: .*|Remove the app|Unprotected|Not protected yet)$");
        foreach (var code in Langs)
        {
            var t = Loc.Load(code);
            var bad = t.Keys.Where(k => oldKey.IsMatch(k)).ToList();
            check($"Nomes fixos {code}: nenhuma chave com um nome antigo", bad.Count == 0, string.Join(" | ", bad.Take(5)));
        }

        // os três comandos e o menu têm o mesmo nome nas quatro línguas
        // por língua: Quick actions, Next account, Change IP & rejoin, Change IP (uma língua nova acrescenta aqui a sua linha)
        var names = new Dictionary<string, string[]>
        {
            ["pt-BR"] = new[] { "Ações rápidas", "Próxima conta", "Trocar IP e reentrar", "Trocar IP" },
            ["es"] = new[] { "Acciones rápidas", "Siguiente cuenta", "Cambiar IP y reentrar", "Cambiar IP" },
            ["ru"] = new[] { "Быстрые действия", "Следующий аккаунт", "Сменить IP и перезайти", "Сменить IP" },
            ["tr"] = new[] { "Hızlı işlemler", "Sonraki hesap", "IP değiştir ve yeniden katıl", "IP değiştir" },
            ["pl"] = new[] { "Szybkie akcje", "Następne konto", "Zmień IP i dołącz ponownie", "Zmień IP" },
            ["de"] = new[] { "Schnellaktionen", "Nächstes Konto", "IP wechseln & rejoinen", "IP wechseln" },
        };
        string[] commands = { "Quick actions", "Next account", "Change IP & rejoin", "Change IP" };
        foreach (var code in Langs)
        {
            var t = Loc.Load(code);
            check($"Nomes fixos {code}: a língua tem a sua linha de nomes neste teste", names.ContainsKey(code), "");
            if (!names.TryGetValue(code, out var n)) continue;
            var wrong = commands.Select((c, j) => (c, j)).Where(x => x.c != "Quick actions" || t.ContainsKey(x.c))
                .Where(x => !t.TryGetValue(x.c, out var v) || v != n[x.j]).Select(x => x.c).ToList();
            check($"Nomes fixos {code}: Next account, Change IP & rejoin e Change IP com a tradução da tabela", wrong.Count == 0, string.Join(" | ", wrong));
            // uma frase que fala de um comando usa o nome do comando
            var named = t.Where(kv => kv.Key.Contains("Next account") && !kv.Key.StartsWith("Steps of") && !kv.Key.StartsWith("Accounts Next")
                                       && !kv.Value.Contains(n[1], StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key[..Math.Min(40, kv.Key.Length)]).ToList();
            check($"Nomes fixos {code}: as frases com Next account dizem {n[1]}", named.Count == 0, string.Join(" | ", named.Take(4)));
        }

        // um verbo só para o rejoin, e as palavras que se repetiam com outra forma
        var es = Loc.Load("es");
        var esRejoin = es.Where(kv => (kv.Key.Contains("rejoin", StringComparison.OrdinalIgnoreCase) || kv.Key.Contains("Change IP &")) && Regex.IsMatch(kv.Value, "reconect|reingres", RegexOptions.IgnoreCase))
            .Select(kv => kv.Key[..Math.Min(40, kv.Key.Length)]).ToList();
        check("Nomes fixos es: o rejoin é reentrar (sem reconectar nem reingresar)", esRejoin.Count == 0, string.Join(" | ", esRejoin));
        check("Nomes fixos es: Nueva IP, Todo el PC, fugas e Configuración", !es.Values.Any(v => v.Contains("Nuevo IP") || v.Contains("PC completo") || v.Contains("filtraciones") || v.Contains("Ajustes de esta"))
            && es["Leak test"] == "Prueba de fugas", "");
        check("Nomes fixos es: Activar e Desactivar a proteção, On e Off no mesmo género",
            !es.Values.Any(v => Regex.IsMatch(v, "(Encender|encender|Apagar|apagar) la protección")) && es["On"] == "Activado" && es["Off"] == "Desactivado", "");
        var ru = Loc.Load("ru");
        check("Nomes fixos ru: перезайти, sem Сменить IP и вернуться", !ru.Values.Any(v => v.Contains("Сменить IP и вернуться")), "");
        // pl: the rejoin is dołącz ponownie, Allow all is Odblokuj wszystkie, a tap on the phone is dotknij, Checks is Diagnostyka
        var pl = Loc.Load("pl");
        var plOld = pl.Where(kv => Regex.IsMatch(kv.Value, "Zmień IP i wróć|Zezwól na wszystkie|[Ss]tuknij|Kontrole|tethering(u)? USB|do Zmień IP"))
            .Select(kv => kv.Key[..Math.Min(40, kv.Key.Length)]).ToList();
        check("Nomes fixos pl: dołącz ponownie, Odblokuj wszystkie, dotknij, Diagnostyka, tethering przez USB", plOld.Count == 0, string.Join(" | ", plOld.Take(4)));
        // de: Allow all is Alle freigeben, the leak test IP-Leak-Test, the ADB tool ADB-Tool, full imperatives (Wähle, Prüfe, Klicke auf)
        if (LocTests.Translated.Contains("de"))
        {
            var de = Loc.Load("de");
            var deOld = de.Where(kv => Regex.IsMatch(kv.Value, @"Alle erlauben|Lecktest|Handy-Tool|Bereichs-Bann|Absturzabbild|Steam aufräumen|(?<!\p{L})(Wähl|Prüf|Drück|drück|Steck|Entsperr|Probier|Installier|Kopier)(?=[ ,.:]|$)"))
                .Select(kv => kv.Key[..Math.Min(40, kv.Key.Length)]).ToList();
            check("Nomes fixos de: Alle freigeben, IP-Leak-Test, ADB-Tool, Steam-Bereinigung e imperativos inteiros", deOld.Count == 0, string.Join(" | ", deOld.Take(4)));
        }
        check("Nomes fixos pl: Allow all e Checks com o nome da tabela", pl["Allow all"] == "Odblokuj wszystkie" && pl["Checks"] == "Diagnostyka", "");
        var pt = Loc.Load("pt-BR");
        check("Nomes fixos pt-BR: Ligar e Desligar a proteção, On e Off no mesmo género, o IP novo, Excluir",
            !pt.Values.Any(v => Regex.IsMatch(v, "(Ativar|Desativar) (a )?proteção")) && pt["On"] == "Ligado" && pt["Off"] == "Desligado"
            && pt["the new IP"] == "o IP novo" && pt["Delete log files"].StartsWith("Excluir") && pt["Delete my stats"].StartsWith("Excluir"), "");

        // o fim do Phone setup não se chama Close (o X da janela, que fecha a app, chama-se assim)
        check("Nomes fixos: o fim do Phone setup diz Close setup ou Done, nunca Close",
            MainWindow.SetupEnd(false, false, false).Close == "Close setup" && MainWindow.SetupEnd(true, false, false).Close == "Close setup"
            && MainWindow.SetupEnd(true, true, false).Close == "Done" && files[Path.Combine("src", "MainWindow.xaml")].Contains("x:Name=\"SetupCloseBtn\" Content=\"Close setup\""), "");
    }
}
