#nullable enable
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

// Guarda do repositório público: nenhum ficheiro de texto seguido pelo git fala do dono, de AIs ou ferramentas de trabalho, de
// pacotes de um plano, de caminhos deste PC, nem tem IPv4 públicos que não sejam de documentação (RFC 5737) ou da lista abaixo,
// cada um com o porquê. Fora da procura: este ficheiro, as secções já publicadas do CHANGELOG, as notas das releases já
// publicadas, site/llms.txt e a cópia dele na raiz (llms.txt, igual por teste em tools/site-seo.test.mjs) e tests/fixtures/
// (a configuração pública dos relays da Valve, guardada tal como veio).
static class RepoPublicoTests
{
    // Palavras e nomes que não podem aparecer (ignora maiúsculas onde a palavra é comum).
    static readonly Regex Palavras = new(@"\bthe owner\b|\bo dono\b", RegexOptions.IgnoreCase);
    static readonly Regex Nomes = new(@"\bCodex\b|\bAstra\b|\bClaude|\bChatGPT|\bGPT-|\bFable\b|\bOpus\b|\bSonnet\b");
    static readonly Regex Pacotes = new(@"\b[Pp]ackage [A-Z]\b|\b[Pp]acote [A-Z]\b");

    // Nomes de robôs e origens que o código usa a sério: a regex de bots das páginas e a origem de quem chega pelo chatgpt.com.
    // e o nome que o painel dá a essa origem ('chatgpt.com': 'ChatGPT').
    static readonly Regex Funcional = new(@"'chatgpt\.com':\s*'ChatGPT'|ClaudeBot|Claude-SearchBot|Claude-User|ChatGPT-User|chatgpt\.com|claude\.ai");

    // Caminhos deste PC. C:\Users\<nome> só com nomes de exemplo (os testes das máscaras precisam de um utilizador).
    static readonly Regex Dev = new(@"C:[\\/]+dev[\\/]", RegexOptions.IgnoreCase);
    static readonly Regex Users = new(@"C:[\\/]+Users[\\/]+([^\\/""'\s<>•{}()]+)", RegexOptions.IgnoreCase);
    static readonly HashSet<string> UtilizadoresDeExemplo = new(StringComparer.OrdinalIgnoreCase)
    {
        "x", "Someone", "Nome", "Ana", "Outra", "Public", "user", "you", "Exemplo", "name",
    };

    static readonly Regex Ipv4 = new(@"(?<![\w.])(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(?![\w.])");

    // IPv4 públicos que podem estar no repo, e porquê.
    static readonly HashSet<string> IpsConhecidos = new()
    {
        "1.1.1.1", "1.0.0.1", "8.8.8.8", "8.8.4.4", "9.9.9.9",          // resolvers públicos que a app usa para sondar a rota
        "200.1.1.1",                                                      // a sonda da metade de cima (Adapters.PcProbeIpHigh)
        "1.2.3.4", "5.6.7.8", "5.5.5.5", "2.2.2.2", "6.6.6.6",            // endereços de brincar nos testes de parsing
        "1.0.0.0", "1.0.0.255", "1.0.1.0", "2.0.0.0", "128.0.0.0", "130.0.0.0", "131.0.0.0", "9.0.0.0", // limites, versões de manifesto e de Chrome
        "2.5.4.6", "2.5.4.10",                                            // OIDs X.509 (país e organização) no Adb.cs
        "172.15.0.1", "172.32.0.1", "100.63.0.1", "100.128.0.1", "185.53.1.10", // fronteiras das gamas privadas nos testes
        "198.51.3.4", "198.51.7.200", "198.52.100.23",                    // o mesmo /16 que 198.51.100.0/24 e outro /16, para IpRange
    };

    // Gamas da Valve (relays e servidores oficiais), lidas pela app da configuração pública da Steam.
    static readonly string[] GamasValve =
    {
        "155.133.", "162.254.", "185.25.18", "205.196.6.", "45.121.18", "146.66.", "103.28.54.", "103.10.12", "208.78.164.", "208.64.200.", "192.69.96.",
    };

    // Nomes de antes do Pickroute que ficam de propósito, e porquê. Fora destes, src já não tem o nome antigo entre aspas (só o
    // AppIds.cs o define, nos nomes Legacy* que a app lê para mudar uma cópia antiga e nestes); os textos visíveis, os docs e o
    // site são vistos em tests/NomeDentroTests.cs.
    static readonly Dictionary<string, string> NomeAntigoFica = new()
    {
        ["AppIds.InstanceLock"] = "o cadeado de instância única das cópias antigas: com o mesmo nome, uma cópia nova e uma antiga veem-se uma à outra",
        ["AppIds.ShowEvent"] = "o evento que traz a janela da cópia que corre: o mesmo das cópias antigas, como o cadeado",
        ["AppIds.UninstallEvent"] = "o evento do botão Uninstall do Windows com uma cópia a correr: o mesmo das cópias antigas, como o cadeado",
        ["AppIds.SignedName"] = "o começo da mensagem que a chave das releases assina (tools/release-key.mjs): as cópias instaladas conferem as releases novas com ele",
        ["AppIds.SecretPrefix"] = "o começo da entropia do DPAPI dos segredos e das sessões Steam guardados: com outro, a app já não os lia",
        ["stats.cs2ipchanger.workers.dev"] = "o endereço workers.dev da conta do Worker: mudá-lo muda o de todos os Workers da conta e as cópias instaladas deixam de o encontrar",
    };

    public static void Run(Action<string, bool, string> check)
    {
        Proprio(check);
        var repo = SecurityTests.Repo();
        NomeAntigo(check, repo);
        var p = Process.Start(new ProcessStartInfo("git", "ls-files") { WorkingDirectory = repo, RedirectStandardOutput = true, UseShellExecute = false })!;
        var files = p.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Trim()).ToList();
        p.WaitForExit();
        var binary = new[] { ".png", ".gif", ".webp", ".ico", ".wav", ".woff2", ".zip", ".exe", ".jpg", ".jpeg", ".mp4", ".webm", ".pdf", ".ttf", ".otf" };
        var version = Regex.Match(File.ReadAllText(Path.Combine(repo, "src", "ServerRouteTool.csproj")), "<Version>([^<]+)</Version>").Groups[1].Value;
        var hits = new List<string>();
        foreach (var f in files)
        {
            if (binary.Contains(Path.GetExtension(f).ToLowerInvariant()) || f == "tests/RepoPublicoTests.cs" || f == "site/llms.txt" || f == "llms.txt"
                || f.StartsWith("tests/fixtures/") || Publicada(f, version)) continue;
            var path = Path.Combine(repo, f);
            if (!File.Exists(path)) continue;
            var text = File.ReadAllText(path);
            if (f == "CHANGELOG.md") text = PorPublicar(text);
            hits.AddRange(Achados(text).Select(h => $"{f}: {h}"));
        }
        check("Repo público: nenhum ficheiro fala do dono, de AIs, de pacotes do plano, de caminhos deste PC nem tem IPv4 públicos fora da lista",
            hits.Count == 0, $"{hits.Count}: " + string.Join(" | ", hits.Take(12)));

        // Every npm tool the docs and scripts tell someone to run or install names its version: "npx wrangler" alone runs
        // whatever npm serves that day, with the Cloudflare login at hand
        var loose = new List<string>();
        foreach (var f in files.Where(f => (f.StartsWith("docs/") || f.StartsWith("tools/") || f.StartsWith("worker/"))
            && f != "worker/stats/src/assets.js" && !binary.Contains(Path.GetExtension(f).ToLowerInvariant())))
        {
            var path = Path.Combine(repo, f);
            if (File.Exists(path)) loose.AddRange(SemVersao(File.ReadAllText(path)).Select(h => $"{f}: {h}"));
        }
        check("Repo público: npx e npm i em docs, tools e worker dizem sempre a versão (wrangler@x.y.z)",
            loose.Count == 0, $"{loose.Count}: " + string.Join(" | ", loose.Take(12)));
        check("Repo público: o detetor de npx sem versão apanha os maus e deixa os bons",
            SemVersao("run npx wrangler deploy").Count == 1 && SemVersao("npm i -g wrangler").Count == 1 && SemVersao("npm i three@0.186.1 esbuild").Count == 1
            && SemVersao("npm install playwright && npx playwright install chromium").Count == 2
            && SemVersao("npx wrangler@4.101.0 deploy; npm i -g wrangler@4.101.0; npm i three@0.186.1 esbuild@0.28.2 in any folder; npm ci --no-audit").Count == 0, "");
    }

    static readonly Regex Npx = new(@"\bnpx\s+((?:-\S+\s+)*)(@?[a-z][\w./-]*)(@[\w.-]+)?");
    static readonly Regex NpmInstall = new(@"\bnpm\s+(?:i|install)\b((?:\s+(?:-\S+|@?[a-z][\w./-]*(?:@[\w.-]+)?))+)");

    static readonly HashSet<string> Prosa = new() { "in", "and", "then", "or", "to", "the", "on", "from", "with" };

    /// <summary>The "npx tool" and "npm i package" in a text that name no version.</summary>
    public static List<string> SemVersao(string text)
    {
        var found = new List<string>();
        foreach (Match m in Npx.Matches(text))
            if (!m.Groups[3].Success) found.Add($"\"{m.Value.Trim()}\"");
        foreach (Match m in NpmInstall.Matches(text))
            foreach (var p in m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (Prosa.Contains(p)) break;   // "npm i paper@0.12.18 in any folder": the sentence goes on
                if (!p.StartsWith("-") && p.LastIndexOf('@') <= 0) found.Add($"\"npm i {p}\"");
            }
        return found;
    }

    /// <summary>O nome antigo em src: entre aspas só no AppIds.cs, e os que ficam de propósito ainda são os das cópias instaladas.</summary>
    static void NomeAntigo(Action<string, bool, string> check, string repo)
    {
        var src = Path.Combine(repo, "src");
        var literal = new Regex("\"[^\"\\r\\n]*(CS2IPChanger|CS2 IP Changer)[^\"\\r\\n]*\"");
        string Sep(string d) => Path.DirectorySeparatorChar + d + Path.DirectorySeparatorChar;
        var hits = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Sep("Privado")) && !f.Contains(Sep("obj")) && !f.Contains(Sep("bin")) && Path.GetFileName(f) != "AppIds.cs")
            .SelectMany(f => File.ReadLines(f).Select((l, i) => (f, i, l)))
            .Where(x => !x.l.TrimStart().StartsWith("//") && literal.IsMatch(x.l))
            .Select(x => Path.GetRelativePath(repo, x.f) + ":" + (x.i + 1)).ToList();
        check("Repo público: o nome antigo só está entre aspas no AppIds.cs (o resto de src diz Pickroute)", hits.Count == 0, string.Join(", ", hits));
        var kept = new[] { SRT.Core.AppIds.InstanceLock, SRT.Core.AppIds.ShowEvent, SRT.Core.AppIds.UninstallEvent, SRT.Core.AppIds.SignedName, SRT.Core.AppIds.SecretPrefix };
        var host = NomeAntigoFica.Keys.Single(k => k.Contains('.') && !k.StartsWith("AppIds."));
        check("Repo público: os nomes antigos da lista de exceções ainda são os das cópias instaladas, cada um com o porquê",
            kept.All(k => k.Contains(SRT.Core.AppIds.LegacyName)) && NomeAntigoFica.Count == kept.Length + 1 && NomeAntigoFica.Values.All(v => v.Length > 20)
            && File.ReadAllText(Path.Combine(src, "Core", "Telemetry.cs")).Contains("https://" + host + "/v1") && SRT.Core.Updater.WorkerBase == "https://" + host,
            string.Join(", ", kept));
    }

    /// <summary>O que a guarda acha num texto: uma entrada por achado, com a linha.</summary>
    public static List<string> Achados(string text)
    {
        var found = new List<string>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = Funcional.Replace(lines[i], "");
            foreach (var r in new[] { Palavras, Nomes, Pacotes, Dev })
                foreach (Match m in r.Matches(line)) found.Add($"{i + 1} \"{m.Value}\"");
            foreach (Match m in Users.Matches(line))
                if (!UtilizadoresDeExemplo.Contains(m.Groups[1].Value.TrimEnd('.', ',', ';', ':'))) found.Add($"{i + 1} \"{m.Value}\"");
            foreach (Match m in Ipv4.Matches(line))
                if (Publico(m)) found.Add($"{i + 1} {m.Value}");
        }
        return found;
    }

    static bool Publico(Match m)
    {
        var o = Enumerable.Range(1, 4).Select(k => int.Parse(m.Groups[k].Value)).ToArray();
        if (o.Any(x => x > 255)) return false;
        var ip = m.Value;
        if (o[0] is 0 or 10 or 127 || o[0] >= 224) return false;                         // esta rede, privada, loopback, multicast e reservada
        if (o[0] == 169 && o[1] == 254 || o[0] == 192 && o[1] == 168) return false;         // link-local e privada
        if (o[0] == 172 && o[1] is >= 16 and <= 31 || o[0] == 100 && o[1] is >= 64 and <= 127) return false; // privada e CGNAT
        if (o[0] == 198 && o[1] is 18 or 19) return false;                                   // testes de desempenho (RFC 2544)
        if (ip.StartsWith("192.0.2.") || ip.StartsWith("198.51.100.") || ip.StartsWith("203.0.113.")) return false; // documentação
        return !IpsConhecidos.Contains(ip) && !GamasValve.Any(ip.StartsWith);
    }

    /// <summary>Notas de uma release já publicada (versão até à do csproj): ficam como saíram.</summary>
    static bool Publicada(string f, string current)
    {
        var m = Regex.Match(f, @"^docs/release-(\d+)\.(\d+)\.(\d+)(-[^/]+)?\.md$");
        if (!m.Success) return false;
        var c = Regex.Match(current, @"^(\d+)\.(\d+)\.(\d+)");
        var a = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
        var b = new Version(int.Parse(c.Groups[1].Value), int.Parse(c.Groups[2].Value), int.Parse(c.Groups[3].Value));
        return a <= b;
    }

    /// <summary>Só a parte do CHANGELOG que ainda não saiu (o [Unreleased]); as versões publicadas ficam como estão.</summary>
    static string PorPublicar(string changelog)
    {
        var heads = Regex.Matches(changelog, @"^## \[", RegexOptions.Multiline);
        return heads.Count >= 2 ? changelog[..heads[1].Index] : changelog;
    }

    // A guarda apanha o que deve e deixa o resto (as palavras partidas, para este ficheiro não depender de se excluir a si próprio).
    static void Proprio(Action<string, bool, string> check)
    {
        string J(params string[] p) => string.Concat(p);
        var bad = new[]
        {
            J("as the ", "owner said"), J("como disse o ", "dono"), J("Co", "dex pass"), J("the As", "tra audit"), J("Cla", "ude Design"), J("Chat", "GPT's drawing"),
            J("GPT", "-6.2"), J("package ", "F"), J("pacote ", "D"), J(@"C:\", @"Users\", "jdoe"), J("C:/", "dev/other"), J("home IP 85.", "240.10.20"),
        };
        var missed = bad.Where(b => Achados(b).Count == 0).ToList();
        check("Repo público: a guarda apanha o dono, as AIs, os pacotes, os caminhos e um IP de casa", missed.Count == 0, string.Join(" | ", missed));
        var good = new[]
        {
            "w.__bot=/GPTBot|OAI-SearchBot|ChatGPT-User|ClaudeBot|Claude-SearchBot/i", "ref: chatgpt.com", "'chatgpt.com': 'ChatGPT', 'perplexity.ai'",
            @"any C:\Users\name.", "the folder's owner", "owner page", "only_owner_or_dev_pcs",
            @"C:\Users\x\Downloads", "8.8.8.8 and 1.1.1.1", "192.0.2.20, 198.51.100.37, 203.0.113.160", "10.0.0.1 172.20.10.1 100.64.0.1",
            "155.133.246.36:27015", "Chrome/131.0.0.0", "version 1.1.1", "Package Manager", "a package of fixes",
        };
        var wrong = good.Where(g => Achados(g).Count > 0).ToList();
        check("Repo público: a guarda deixa a regex de bots, os exemplos, os resolvers, a documentação e a Valve", wrong.Count == 0, string.Join(" | ", wrong));
    }
}
