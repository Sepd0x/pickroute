using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// A suite em partes ao mesmo tempo, cada uma no seu processo:
///   dotnet run --project tests -- --partes [n]                   lança as n partes, junta os logs e dá um só veredicto
///   dotnet run --project tests -- --parte i/n                    só a parte i, para repetir uma falha
///   dotnet run --project tests -- --partes [n] --guardar-tempos  e grava o tempo de cada classe em partes-tempos.txt
/// Não há lista de classes: lê-se o Program.cs que foi compilado, chamada a chamada, pela ordem de lá. Uma classe nova entra sozinha.
/// O que toca no que o PC tem de único (processos, pipes, portas, trincos, janelas, adb, registo, relógio) corre em série na parte 1:
/// decide-se pelo código da classe (<see cref="Serie"/>). As verificações escritas no próprio Program.cs também são da parte 1.
/// </summary>
static class Partes
{
    const string Soltos = "Program";
    const int Omissao = 4;
    const double TempoDesconhecido = 5;   // segundos, para uma classe ainda sem medida

    /// <summary>Uma classe chamada no Program.cs, com todas as chamadas dela pela ordem de lá.</summary>
    internal sealed record Unidade(string Nome, List<Chamada> Chamadas, bool Serie, double Segundos);
    internal sealed record Chamada(int Linha, string Classe, string Metodo, string Args);

    // Uma chamada por linha, encostada à esquerda: "await XTests.Run(Check, Env);"
    static readonly Regex ReChamada = new(@"^(?:await )?(\w+)\.(\w+)\((.*)\);\s*(?://.*)?$", RegexOptions.CultureInvariant);
    // As únicas linhas que não são testes, tal e qual: as peças do arranque e do fim. Mudar uma obriga a mudá-la aqui.
    static readonly HashSet<string> Pecas = new(StringComparer.Ordinal)
    {
        "partes:",
        "var ci = Environment.GetEnvironmentVariable(\"CI\") == \"true\";",
        "Paths.Ensure();",
        "if (Partes.Pedida(args)) { if (await Partes.Antes(args, Check, Env)) goto soltos; return await Partes.Depois(args, Check, Env, () => fails); }",
        "if (Saltos.Resumo(saltos.Quantos) is { } saltadas) Console.WriteLine(\"\\n\" + saltadas);",
        "Console.WriteLine(fails == 0 ? \"\\nTUDO OK\" : $\"\\n{fails} FALHA(S)\");",
        "return fails;",
    };
    // Um filtro pela positiva, "--x" escrito por extenso: sem opções não corre nada do que lá está, por isso não é da suite
    static readonly Regex ReFiltro = new(@"^if \(args is \[""--[^""]+""(?:, (?:""[^""]*""|var \w+))*\](?: or \[""--[^""]+""(?:, (?:""[^""]*""|var \w+))*\])*\)\s*(.*)$", RegexOptions.CultureInvariant);
    static readonly Regex ReComentario = new(@"^\s*(//.*)?$", RegexOptions.CultureInvariant);

    // Na dúvida, em série. Só conta código: uma linha que é comentário ou que procura texto no código da app (Contains, IndexOf) não toca em nada.
    static readonly Regex ReSerie = new(@"\bProcessStartInfo\b|\bProcess\.(Start|GetProcess|GetCurrentProcess)|\bSessionProcesses\.|NamedPipe|\bMutex\(|InstanceLock\.|EventWaitHandle|TcpListener|TcpClient|UdpClient|\bSocket\(|HttpListener"
        + @"|\bRegistry\.(CurrentUser|LocalMachine|ClassesRoot)|\bRegistryKey\b|\bClipboard\.|\.Show\(\)|ShowDialog\(\)|SetForeground|\bAdb\.(Find|Status|Start|Run)|\bFirewall\.(CheckEnabled|List|Add|Remove|Apply)"
        + @"|\bNet\.(Scan|BestInterface|ListRoutes|AnyPublicIp|HomePublicIp)|\bStopwatch\b|EnvironmentVariableTarget\.", RegexOptions.CultureInvariant);
    // Um node ou um git a ler o repositório também não.
    static readonly Regex ReNaoEUso = new(@"^\s*//|Contains\(|IndexOf\(|Matches\(|IsMatch\(|new (System\.Diagnostics\.)?ProcessStartInfo\(""(node|git)""", RegexOptions.CultureInvariant);

    // ---------- o plano ----------

    static string Recurso(string nome)
    {
        using var s = typeof(Partes).Assembly.GetManifestResourceStream(nome);
        if (s == null) return null;
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd().Replace("\r\n", "\n");
    }

    static string Fonte(string ficheiro) => Recurso("fonte/" + ficheiro);

    /// <summary>
    /// As chamadas do Program.cs a seguir a "goto partes", pela ordem. Uma linha que não se percebe não se cala: lança, com o número dela.
    /// O que está entre "goto soltos" e o Depois() são as verificações soltas, contadas como uma unidade.
    /// </summary>
    internal static List<Chamada> Ler(string fonte)
    {
        var linhas = fonte.Split('\n');
        var res = new List<Chamada>();
        bool dentro = false, soltos = false, viuSoltos = false, fim = false;
        for (var i = 0; i < linhas.Length; i++)
        {
            var l = linhas[i].TrimEnd('\r');
            if (!dentro) { dentro = l.StartsWith("if (Partes.Pedida(args)) goto partes;", StringComparison.Ordinal); continue; }
            if (l.StartsWith("soltos:", StringComparison.Ordinal)) { soltos = viuSoltos = true; res.Add(new Chamada(i + 1, Soltos, "", "")); continue; }
            if (soltos) { if (l.StartsWith("if (Partes.Pedida(args)) return await Partes.Depois(", StringComparison.Ordinal)) { soltos = false; fim = true; } continue; }
            var m = ReChamada.Match(l);
            if (m.Success && m.Groups[1].Value.EndsWith("Tests", StringComparison.Ordinal)) { res.Add(new Chamada(i + 1, m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value)); continue; }
            if (ReComentario.IsMatch(l) || Pecas.Contains(l.TrimEnd())) continue;
            var filtro = ReFiltro.Match(l);
            if (filtro.Success && UmaInstrucao(filtro.Groups[1].Value)) continue;
            // Um bloco só se salta quando o abre um filtro ou o Env: "{" na linha a seguir, tudo com espaços à esquerda, e "}" sozinho
            if ((filtro.Success && ReComentario.IsMatch(filtro.Groups[1].Value)) || l.TrimEnd() == "void Env(string name, bool ok, string detail = \"\")")
            {
                var j = i + 1;
                if (j < linhas.Length && linhas[j].TrimEnd() == "{")
                {
                    do j++; while (j < linhas.Length && (linhas[j].Trim() == "" || linhas[j].StartsWith(' ')));
                    if (j < linhas.Length && linhas[j].TrimEnd() == "}") { i = j; continue; }
                }
            }
            throw new InvalidOperationException($"Program.cs linha {i + 1}: as partes não sabem correr isto. Põe a verificação numa classe XTests com Run(Check), ou entre \"soltos:\" e o Partes.Depois: {l}");
        }
        if (!dentro || !viuSoltos || !fim) throw new InvalidOperationException("Program.cs: faltam as marcas das partes (goto partes, soltos:, Partes.Depois)");
        return res;
    }

    /// <summary>O que vem depois de "if (...)" na mesma linha é uma só instrução: "return x;" ou "{ ... }", e mais nada a seguir que corresse sempre.</summary>
    static bool UmaInstrucao(string resto)
    {
        resto = Regex.Replace(resto.TrimEnd(), @"\s+//[^""]*$", "");
        if (resto.StartsWith("return ", StringComparison.Ordinal)) return resto.IndexOf(';') == resto.Length - 1;
        if (!resto.StartsWith('{')) return false;
        var fundo = 0;
        for (var k = 0; k < resto.Length; k++)
        {
            if (resto[k] == '{') fundo++;
            else if (resto[k] == '}' && --fundo == 0) return k == resto.Length - 1;
        }
        return false;
    }

    // ---------- a segunda rede: não usa o leitor de cima ----------

    /// <summary>As que têm verificações e a suite inteira não corre, com o porquê.</summary>
    internal static readonly Dictionary<string, string> SoComFiltro = new()
    {
        ["ErrosPorCorrigirTests.Run"] = "só com --por-corrigir: erros conhecidos, que falham até à correção",
    };

    /// <summary>Todos os métodos "Run..." de classes desta build que recebem um Check, vistos no Tests.dll e não no Program.cs.</summary>
    internal static List<string> ComVerificacoes() => typeof(Partes).Assembly.GetTypes().Where(t => !t.IsNested)
        .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsPrivate && m.Name.StartsWith("Run", StringComparison.Ordinal) && m.GetParameters() is [var p, ..] && typeof(Delegate).IsAssignableFrom(p.ParameterType)
            && p.ParameterType.GetMethod("Invoke")!.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(string), typeof(bool), typeof(string) }))
        .Select(m => m.DeclaringType!.Name + "." + m.Name).Distinct().Order(StringComparer.Ordinal).ToList();

    /// <summary>
    /// Dos métodos com verificações, os que não correram nem são chamados no código de uma classe que correu, e não estão em <see cref="SoComFiltro"/>.
    /// </summary>
    internal static List<string> PorCorrer(IEnumerable<string> todos, IEnumerable<string> correram, Func<string, string> fonteDaClasse)
    {
        var feitos = correram.ToHashSet();
        var faltam = todos.Where(m => !feitos.Contains(m) && !SoComFiltro.ContainsKey(m)).ToList();
        var porVer = new Queue<string>(feitos.Select(m => m.Split('.')[0]).Distinct());
        var vistas = new HashSet<string>();
        while (porVer.TryDequeue(out var classe))
        {
            if (!vistas.Add(classe)) continue;
            var codigo = string.Join("\n", (fonteDaClasse(classe) ?? "").Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            foreach (var m in faltam.ToList())
            {
                var (dona, metodo) = (m.Split('.')[0], m.Split('.')[1]);
                var chamada = dona == classe ? @"(?<!static [\w<>. ]*)(?<![\w.])" + metodo + @"\(" : @"\b" + dona + @"\." + metodo + @"\(";
                if (!Regex.IsMatch(codigo, chamada, RegexOptions.CultureInvariant)) continue;
                faltam.Remove(m);
                porVer.Enqueue(dona);
            }
        }
        return faltam;
    }

    internal static bool Serie(string fonteDaClasse) =>
        fonteDaClasse == null || fonteDaClasse.Split('\n').Any(l => ReSerie.IsMatch(l) && !ReNaoEUso.IsMatch(l));

    internal static Dictionary<string, double> LerTempos(string texto) => (texto ?? "").Split('\n')
        .Select(l => l.Trim().Split(' ')).Where(p => p.Length == 2 && p[0] != "#")
        .Select(p => (p[0], ok: double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var s), s)).Where(x => x.ok)
        .GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.Last().s);

    internal static List<Unidade> Unidades(List<Chamada> chamadas, Dictionary<string, double> tempos, Func<string, string> fonteDaClasse) => chamadas
        .GroupBy(c => c.Classe)   // o GroupBy guarda a ordem da primeira chamada
        .Select(g => new Unidade(g.Key, g.ToList(), g.Key == Soltos || Serie(fonteDaClasse(g.Key)), tempos.TryGetValue(g.Key, out var s) ? s : TempoDesconhecido))
        .ToList();

    /// <summary>
    /// Reparte: a série toda na parte 1; o resto, da mais demorada para a mais rápida, sempre para a parte com menos tempo.
    /// Dentro de cada parte fica a ordem do Program.cs. O mesmo plano sai em todos os processos: só depende do que foi compilado.
    /// </summary>
    internal static List<Unidade>[] Repartir(List<Unidade> todas, int n)
    {
        var soma = new double[n];
        var onde = new Dictionary<string, int>();
        foreach (var u in todas.Where(u => u.Serie)) { onde[u.Nome] = 0; soma[0] += u.Segundos; }
        foreach (var u in todas.Where(u => !u.Serie).OrderByDescending(u => u.Segundos).ThenBy(u => u.Nome, StringComparer.Ordinal))
        {
            var p = Array.IndexOf(soma, soma.Min());
            onde[u.Nome] = p;
            soma[p] += u.Segundos;
        }
        return Enumerable.Range(0, n).Select(p => todas.Where(u => onde[u.Nome] == p).ToList()).ToArray();
    }

    internal static string FonteDaClasse(string classe)
    {
        if (Fonte(classe + ".cs") is { } propria) return propria;
        var re = new Regex(@"\bclass " + Regex.Escape(classe) + @"\b", RegexOptions.CultureInvariant);
        return typeof(Partes).Assembly.GetManifestResourceNames().Where(r => r.StartsWith("fonte/", StringComparison.Ordinal)).Select(Recurso).FirstOrDefault(re.IsMatch);
    }

    internal static List<Unidade>[] Plano(int n) => Repartir(Unidades(Ler(Fonte("Program.cs")), LerTempos(Recurso("partes-tempos.txt")), FonteDaClasse), n);

    // ---------- uma parte ----------

    static List<Unidade> _minhas;
    static int _i, _n;

    public static bool Pedida(string[] args) => args.Length > 0 && args[0] == "--parte";

    /// <summary>As classes que vêm antes das verificações soltas. True quando esta parte também tem as soltas.</summary>
    public static async Task<bool> Antes(string[] args, Action<string, bool, string> check, Action<string, bool, string> env)
    {
        var m = Regex.Match(args.Length > 1 ? args[1] : "", @"^([1-9]\d?)/([1-9]\d?)$");
        if (!m.Success || (_i = int.Parse(m.Groups[1].Value)) > (_n = int.Parse(m.Groups[2].Value))) throw new ArgumentException("--parte i/n, com i de 1 a n");
        _minhas = Plano(_n)[_i - 1];
        var corte = _minhas.FindIndex(u => u.Nome == Soltos);
        foreach (var u in corte < 0 ? _minhas : _minhas.Take(corte)) await Correr(u, check, env);
        _relogio = Stopwatch.StartNew();
        return corte >= 0;
    }

    static Stopwatch _relogio;

    /// <summary>As classes que vêm depois das soltas, e a linha de fim: sem ela, quem lançou a parte conta uma FALHA.</summary>
    public static async Task<int> Depois(string[] args, Action<string, bool, string> check, Action<string, bool, string> env, Func<int> fails)
    {
        var corte = _minhas.FindIndex(u => u.Nome == Soltos);
        if (corte >= 0)
        {
            Medida(Soltos, _relogio);
            foreach (var u in _minhas.Skip(corte + 1)) await Correr(u, check, env);
        }
        Console.WriteLine($"PARTE {_i}/{_n} FIM {fails()}");
        return fails();
    }

    static void Medida(string nome, Stopwatch t) => Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"UNIDADE {nome} {t.Elapsed.TotalSeconds:0.00}"));

    static async Task Correr(Unidade u, Action<string, bool, string> check, Action<string, bool, string> env)
    {
        var t = Stopwatch.StartNew();
        foreach (var c in u.Chamadas) await Chamar(c, check, env);
        Medida(u.Nome, t);
    }

    /// <summary>O método que o Program.cs chama nessa linha e o que cada argumento é (Check ou Env); lança se as partes não o souberem chamar.</summary>
    internal static (MethodInfo Metodo, string[] Dados) Achar(Chamada c)
    {
        // Os argumentos como estão no Program.cs: Check, Env, ou um deles embrulhado em "(n, ok, d) => ..."
        var dados = Regex.Replace(c.Args, @"\(n, ok, d\) => (Check|Env)\(n, ok, d\)", "$1").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        // Como o compilador: um método privado da classe não se vê do Program.cs, e o que falta tem de ter valor por omissão
        var metodos = typeof(Partes).Assembly.GetTypes().Where(t => t.Name == c.Classe && !t.IsNested)
            .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(x => x.Name == c.Metodo && !x.IsPrivate && x.GetParameters() is var ps && dados.Length <= ps.Length
                && ps.Take(dados.Length).All(p => typeof(Delegate).IsAssignableFrom(p.ParameterType)) && ps.Skip(dados.Length).All(p => p.HasDefaultValue)).ToArray();
        if (metodos.Length != 1 || dados.Any(d => d is not ("Check" or "Env")))
            throw new InvalidOperationException($"Program.cs linha {c.Linha}: as partes não sabem chamar {c.Classe}.{c.Metodo}({c.Args})");
        return (metodos[0], dados);
    }

    static async Task Chamar(Chamada c, Action<string, bool, string> check, Action<string, bool, string> env)
    {
        var (metodo, dados) = Achar(c);
        var valores = metodo.GetParameters().Select((p, i) => i < dados.Length
            ? Delegate.CreateDelegate(p.ParameterType, dados[i] == "Check" ? check : env, "Invoke") : p.DefaultValue).ToArray();
        if (metodo.Invoke(null, BindingFlags.DoNotWrapExceptions, null, valores, null) is Task espera) await espera;
        Console.WriteLine($"CORREU {metodo.DeclaringType!.Name}.{metodo.Name}");
    }

    // ---------- as partes todas ----------

    sealed class Processo
    {
        public int Parte;
        public Process P;
        public Trabalho Job;
        public string Log;
        public Stopwatch Relogio;
        public Task Leitura;
        public string Morte;   // porque falhou a parte inteira, ou null
        public List<Unidade> Unidades;
        public TimeSpan Durou;
    }

    public static async Task<int> Lancar(string[] args)
    {
        var n = Omissao;
        var guardar = args.Contains("--guardar-tempos");
        var limite = TimeSpan.FromMinutes(20);
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--guardar-tempos") continue;
            if (args[i] == "--limite" && i + 1 < args.Length && double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var min) && min > 0) { limite = TimeSpan.FromMinutes(min); i++; continue; }
            if (i == 1 && int.TryParse(args[i], out var x) && x is >= 1 and <= 16) { n = x; continue; }
            Console.WriteLine($"FALHA Partes: não percebo \"{args[i]}\". Uso: --partes [1 a 16] [--limite minutos] [--guardar-tempos]\n\n1 FALHA(S)");
            return 1;
        }

        var bin = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var raiz = Path.Combine(SecurityTests.Repo(), "tests", "bin", "partes");
        Directory.CreateDirectory(raiz);
        FileStream vez;
        try { vez = new FileStream(Path.Combine(raiz, "em-uso.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { Console.WriteLine("FALHA Partes: já há uma corrida em partes nesta pasta\n\n1 FALHA(S)"); return 1; }
        using var _ = vez;

        List<Unidade>[] plano;
        try { plano = Plano(n); }
        catch (InvalidOperationException ex) { Console.WriteLine($"FALHA Partes: {ex.Message}\n\n1 FALHA(S)"); return 1; }
        // Uma pasta temporária por pasta de trabalho e por parte: duas corridas de worktrees diferentes não se cruzam
        var marca = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(raiz.ToUpperInvariant())))[..8].ToLowerInvariant();
        var total = Stopwatch.StartNew();
        var partes = new List<Processo>();
        using var saida = Console.OpenStandardOutput();
        void Diz(string s) { var b = Console.OutputEncoding.GetBytes(s + Environment.NewLine); saida.Write(b); saida.Flush(); }

        for (var i = 1; i <= n; i++)
        {
            var pasta = Path.Combine(raiz, "p" + i, Path.GetFileName(bin));
            Copiar(bin, pasta);
            var temp = Path.Combine(Path.GetTempPath(), "srt-partes-" + marca, "p" + i);
            Directory.CreateDirectory(temp);
            var psi = new ProcessStartInfo(Path.Combine(pasta, Path.GetFileName(Environment.ProcessPath!)))
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Environment.CurrentDirectory
            };
            psi.ArgumentList.Add("--parte");
            psi.ArgumentList.Add($"{i}/{n}");
            psi.Environment["TEMP"] = psi.Environment["TMP"] = temp;
            var p = new Processo { Parte = i, Unidades = plano[i - 1], Log = Path.Combine(raiz, $"parte-{i}.log"), Job = new Trabalho(), Relogio = Stopwatch.StartNew() };
            p.P = Process.Start(psi)!;
            p.Job.Junta(p.P);
            p.Leitura = Ler(p);
            partes.Add(p);
        }
        Diz($"{n} partes, {plano.Sum(x => x.Count)} classes: " + string.Join(", ", partes.Select(p => $"parte {p.Parte} PID {p.P.Id} ({p.Unidades.Count} classes, ~{p.Unidades.Sum(u => u.Segundos):0} s)")));

        var falhas = 0;
        var saltos = 0;
        var tempos = new Dictionary<string, double>();
        var correram = new List<string>();
        var espera =partes.ToDictionary(p => Acabar(p, limite));
        while (espera.Count > 0)
        {
            var t = await Task.WhenAny(espera.Keys);
            var p = espera[t];
            espera.Remove(t);
            await t;
            var bytes = File.ReadAllBytes(p.Log);
            Diz($"\n===== PARTE {p.Parte}/{n}, {p.Durou.TotalSeconds:0} s =====");
            saida.Write(bytes);
            var (f, s, erros) = Julgar(Console.OutputEncoding.GetString(bytes), p.Parte, n, p.Morte == null ? p.P.ExitCode : null, p.Unidades, tempos);
            falhas += f;
            saltos += s;
            if (p.Morte != null) erros = erros.Prepend(p.Morte).ToList();
            foreach (var e in erros) Diz($"\nFALHA Parte {p.Parte}/{n}: {e}");
            falhas += erros.Count;
            correram.AddRange(Regex.Matches(Console.OutputEncoding.GetString(bytes), @"^CORREU ([\w.]+)\r?$", RegexOptions.Multiline).Select(m => m.Groups[1].Value));
        }
        var porCorrer = PorCorrer(ComVerificacoes(), correram, FonteDaClasse);
        if (porCorrer.Count > 0)
        {
            Diz($"\nFALHA Partes: {porCorrer.Count} com verificações por correr: {string.Join(", ", porCorrer.Take(20))}. Se só correm com um filtro, põe-nas em Partes.SoComFiltro com o porquê");
            falhas++;
        }

        Diz($"\nPartes em {total.Elapsed.TotalSeconds:0} s: " + string.Join(", ", partes.Select(p => $"{p.Parte} em {p.Durou.TotalSeconds:0} s")));
        if (guardar && falhas == 0) GuardarTempos(tempos, plano.SelectMany(x => x));
        if (Saltos.Resumo(saltos) is { } saltadas) Diz("\n" + saltadas);
        Diz(falhas == 0 ? "\nTUDO OK" : $"\n{falhas} FALHA(S)");
        return falhas == 0 ? 0 : 1;
    }

    /// <summary>
    /// O que o log de uma parte diz: quantas FALHA e SALTO, e o que está errado na parte em si. Não basta não haver FALHA: a parte tem de
    /// ter a linha de fim, um código de saída que bate certo e todas as classes que lhe calharam. código null = a parte foi morta por nós.
    /// </summary>
    internal static (int Falhas, int Saltos, List<string> Erros) Julgar(string log, int i, int n, int? codigo, List<Unidade> unidades, Dictionary<string, double> tempos)
    {
        var linhas = log.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var falhas = linhas.Count(l => l.StartsWith("FALHA ", StringComparison.Ordinal));
        var saltos = linhas.Count(Saltos.EUmSalto);
        var erros = new List<string>();
        var feitas = new HashSet<string>();
        foreach (var p in linhas.Where(l => l.StartsWith("UNIDADE ", StringComparison.Ordinal)).Select(l => l.Split(' ')).Where(p => p.Length == 3))
        {
            feitas.Add(p[1]);
            if (double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var s)) tempos[p[1]] = s;
        }
        var fim = linhas.LastOrDefault(l => l.StartsWith($"PARTE {i}/{n} FIM ", StringComparison.Ordinal));
        var faltam = unidades.Where(u => !feitas.Contains(u.Nome)).Select(u => u.Nome).ToList();
        if (codigo != null && fim == null) erros.Add($"acabou sem a linha de fim, código de saída {codigo}");
        else if (codigo != null && codigo != falhas) erros.Add($"código de saída {codigo} com {falhas} FALHA no log");
        else if (fim != null && fim != $"PARTE {i}/{n} FIM {falhas}") erros.Add($"a linha de fim não bate certo com {falhas} FALHA no log: {fim}");
        if (faltam.Count > 0) erros.Add($"{faltam.Count} classe(s) por correr, a começar por {faltam[0]}");
        return (falhas, saltos, erros);
    }

    // Bytes tal e qual: o que a parte escreve é o que fica no log, seja qual for a página de código
    static async Task Ler(Processo p)
    {
        using var f = new FileStream(p.Log, FileMode.Create, FileAccess.Write, FileShare.Read);
        var trinco = new SemaphoreSlim(1);
        async Task De(Stream s)
        {
            var b = new byte[8192];
            for (int k; (k = await s.ReadAsync(b)) > 0;)
            {
                await trinco.WaitAsync();
                try { f.Write(b, 0, k); f.Flush(); } finally { trinco.Release(); }
            }
        }
        var tarefas = Task.WhenAll(De(p.P.StandardOutput.BaseStream), De(p.P.StandardError.BaseStream));
        // Um neto que fique vivo (o servidor do adb) segura a saída aberta: 3 s depois de a parte acabar já se leu tudo o que é dela
        await Task.WhenAny(tarefas, Task.Run(async () => { await p.P.WaitForExitAsync(CancellationToken.None); await Task.Delay(3000); }));
        await trinco.WaitAsync();   // fica fechado: nada escreve no ficheiro depois disto
    }

    static async Task Acabar(Processo p, TimeSpan limite)
    {
        var fim = Task.Run(() => p.P.WaitForExit(limite));
        if (!await fim)
        {
            p.Morte = $"presa, sem acabar em {limite.TotalMinutes:0.##} min; foi terminada";
            p.Job.Mata();
            p.P.WaitForExit(10000);
        }
        p.Durou = p.Relogio.Elapsed;
        await p.Leitura;
        // Se rebentou, o que ela abriu fecha com ela; só quem chegou à linha de fim deixa o adb a correr
        if (p.Morte == null && !File.ReadAllText(p.Log).Contains($"PARTE {p.Parte}/")) p.Job.Mata();
        p.Job.Larga();
    }

    // Só o que mudou: a pasta de dados (SRT_Dados) de cada parte fica, como na suite de um processo
    static void Copiar(string de, string para)
    {
        foreach (var f in Directory.EnumerateFiles(de, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(de, f);
            if (rel.StartsWith(SRT.Core.AppIds.DataFolder, StringComparison.OrdinalIgnoreCase)) continue;
            var alvo = Path.Combine(para, rel);
            var a = new FileInfo(f);
            var b = new FileInfo(alvo);
            if (b.Exists && b.Length == a.Length && b.LastWriteTimeUtc == a.LastWriteTimeUtc) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(alvo)!);
            File.Copy(f, alvo, true);
        }
    }

    static void GuardarTempos(Dictionary<string, double> tempos, IEnumerable<Unidade> todas)
    {
        var linhas = todas.Select(u => u.Nome).Distinct().OrderBy(x => x, StringComparer.Ordinal)
            .Select(x => string.Create(CultureInfo.InvariantCulture, $"{x} {tempos[x]:0.0}"));
        File.WriteAllText(Path.Combine(SecurityTests.Repo(), "tests", "partes-tempos.txt"),
            "# Segundos de cada classe, só para equilibrar as partes (dotnet run --project tests -- --partes --guardar-tempos). Uma classe que falte aqui corre na mesma.\n"
            + string.Join("\n", linhas) + "\n");
    }

    /// <summary>
    /// Um job do Windows por parte: se quem lançou morrer (Ctrl+C, janela fechada, processo terminado), o Windows fecha o job e a parte com
    /// tudo o que ela abriu. No fim normal o job larga-se, para o servidor do adb ficar a correr como na suite de um processo.
    /// </summary>
    sealed class Trabalho
    {
        readonly nint _h;

        public Trabalho()
        {
            _h = CreateJobObject(0, null);
            Limite(0x2000);   // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        }

        void Limite(uint flags)
        {
            var i = new Info { LimitFlags = flags };
            if (!SetInformationJobObject(_h, 9, ref i, Marshal.SizeOf<Info>())) throw new System.ComponentModel.Win32Exception();
        }

        public void Junta(Process p)
        {
            if (!AssignProcessToJobObject(_h, p.Handle) && !p.HasExited) throw new System.ComponentModel.Win32Exception();
        }

        public void Mata() => TerminateJobObject(_h, 1);
        public void Larga() { Limite(0); CloseHandle(_h); }

        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION em 64 bits
        [StructLayout(LayoutKind.Sequential)]
        struct Info
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public nuint Affinity;
            public uint PriorityClass, SchedulingClass;
            public ulong Io1, Io2, Io3, Io4, Io5, Io6;
            public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint CreateJobObject(nint a, string nome);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(nint h, int classe, ref Info i, int tamanho);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(nint h, nint p);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateJobObject(nint h, uint codigo);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(nint h);
    }
}
