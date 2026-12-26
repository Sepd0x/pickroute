#nullable enable
using System.Reflection;
using System.Runtime.InteropServices;
using SRT.Core;

// A escrita de uma regra (Firewall.Apply) quando o Windows responde 0x80070002 a meio, porque outra coisa tirou a regra: as regras vivem
// em memória, com os mesmos nomes e propriedades das do Windows, e nada mexe na Firewall deste PC.
static class FirewallNaoEncontraTests
{
    const int NaoExiste = unchecked((int)0x80070002), Negado = unchecked((int)0x80070005);
    const string Nome = "Pickroute - Teste";

    public sealed class Regra
    {
        string? _name;
        public Func<Regra, bool>? SemRegra;   // o Windows já não a encontra quando lhe mudam o nome
        public string? Name
        {
            get => _name;
            set { if (SemRegra?.Invoke(this) == true) throw Marshal.GetExceptionForHR(NaoExiste)!; _name = value; }
        }
        public string? Description { get; set; }
        public string? Grouping { get; set; }
        public int Direction { get; set; }
        public int Action { get; set; }
        public int Protocol { get; set; }
        public string? RemotePorts { get; set; }
        public string? ApplicationName { get; set; }
        public string? RemoteAddresses { get; set; }
        public string? LocalAddresses { get; set; }
        public int Profiles { get; set; }
        public bool Enabled { get; set; }
    }

    /// <summary>A lista de regras do Windows: Item, Add, Remove e percorrer. Cada gancho corre antes do pedido.</summary>
    public sealed class Regras : System.Collections.IEnumerable
    {
        public readonly List<Regra> Ha = new();
        public int Adds, Removes;
        public Action<string>? AntesDeTirar, DepoisDeVer;
        public Action<Regra>? AntesDeJuntar;
        public object Item(string name)
        {
            var r = Ha.FirstOrDefault(x => x.Name == name) ?? throw Marshal.GetExceptionForHR(NaoExiste)!;
            DepoisDeVer?.Invoke(name);
            return r;
        }
        public void Add(Regra r) { Adds++; AntesDeJuntar?.Invoke(r); Ha.Add(r); }
        public void Remove(string name) { Removes++; AntesDeTirar?.Invoke(name); if (Ha.FirstOrDefault(x => x.Name == name) is { } r) Ha.Remove(r); }
        public System.Collections.IEnumerator GetEnumerator() => Ha.ToList().GetEnumerator();
    }

    static Regra Velha(string name) => new() { Name = name, RemoteAddresses = "192.0.2.1" };

    /// <summary>Escreve a regra e devolve o erro que saiu (null: correu bem) e as linhas do Log.</summary>
    static (Exception? Erro, List<string> Log) Escreve(Regras regras, Func<Regra>? nova = null, bool outraVez = false)
    {
        if (!outraVez) SRT.Core.Log.Again("fwapply|");
        var linhas = new List<string>();
        void On(LogEntry e) { lock (linhas) if (e.Text.Contains(Nome)) linhas.Add(e.Text); }
        SRT.Core.Log.Added += On;
        try
        {
            var m = typeof(Firewall).GetMethods(BindingFlags.NonPublic | BindingFlags.Static).Single(x => x.Name == "Apply");
            m.Invoke(null, [new Firewall.FwRule(Nome, new[] { "192.0.2.10" }, null, null, "t"), (Func<object>)(() => regras), (Func<object>)(() => nova?.Invoke() ?? new Regra())]);
            return (null, linhas);
        }
        catch (TargetInvocationException ex) { return (ex.InnerException, linhas); }
        finally { SRT.Core.Log.Added -= On; }
    }

    static bool SoAFinal(Regras r) => r.Ha.Count == 1 && r.Ha[0].Name == Nome && r.Ha[0].RemoteAddresses == "192.0.2.10" && r.Ha[0].Enabled;
    static string Como(Regras r, Exception? e, List<string> log) => $"{e?.GetBaseException().Message} | {string.Join(", ", r.Ha.Select(x => x.Name))} | adds {r.Adds}, removes {r.Removes} | {string.Join(" / ", log)}";

    public static void Run(Action<string, bool, string> check)
    {
        var r = new Regras(); r.Ha.Add(Velha(Nome));
        var (e, log) = Escreve(r);
        check("Firewall 0x80070002: sem nada de estranho, fica só a regra nova, sem linhas no Log", e == null && SoAFinal(r) && r.Adds == 1 && log.Count == 0, Como(r, e, log));

        // A: a regra antiga sai entre a app a ver e a tirar
        r = new Regras(); r.Ha.Add(Velha(Nome));
        var a = r;
        r.AntesDeTirar = n => { if (n == Nome) { a.Ha.RemoveAll(x => x.Name == n); throw Marshal.GetExceptionForHR(NaoExiste)!; } };
        (e, log) = Escreve(r);
        check("Firewall 0x80070002: a regra antiga saiu antes de a app a tirar: fica a nova, à primeira", e == null && SoAFinal(r) && r.Adds == 1, Como(r, e, log));

        // B: a provisória sai antes de receber o nome final
        r = new Regras(); r.Ha.Add(Velha(Nome));
        var b = r; var vezes = 0;
        (e, log) = Escreve(r, () => new Regra { SemRegra = x => x.Name != null && ++vezes == 1 && b.Ha.Remove(x) });
        check("Firewall 0x80070002: a provisória saiu antes de mudar de nome: a segunda vez deixa a regra final", e == null && SoAFinal(r) && r.Adds == 2, Como(r, e, log));
        check("Firewall 0x80070002: e o Log diz o passo e o código", log.Count == 1 && log[0].Contains("\"rename\"") && log[0].Contains("0x80070002") && log[0].Contains("once more"), Como(r, e, log));

        // A provisória sai logo depois de entrar, com a antiga já tirada: dantes acabava calado e sem nenhuma regra
        r = new Regras(); r.Ha.Add(Velha(Nome));
        var c = r; vezes = 0;
        r.AntesDeTirar = n => { if (n == Nome && ++vezes == 1) c.Ha.RemoveAll(x => x.Name != Nome); };
        (e, log) = Escreve(r);
        check("Firewall 0x80070002: a provisória desaparecida não acaba calada: escreve outra vez", e == null && SoAFinal(r) && r.Adds == 2, Como(r, e, log));

        var some = new Regras();
        (e, log) = Escreve(some, () => new Regra { SemRegra = x => { if (x.Name == null) return false; some.Ha.Remove(x); return true; } });
        check("Firewall 0x80070002: se desaparece sempre, o erro sai (a app não diz que bloqueia)", e?.GetBaseException().HResult == NaoExiste && some.Ha.Count == 0 && some.Adds == 2
            && log.Any(x => x.Contains("second time")), Como(some, e, log));

        // C: juntar falha sempre
        r = new Regras { AntesDeJuntar = _ => throw Marshal.GetExceptionForHR(NaoExiste)! }; r.Ha.Add(Velha(Nome));
        (e, log) = Escreve(r);
        check("Firewall 0x80070002: juntar falha sempre: o erro sai à segunda e a regra antiga fica", e?.GetBaseException().HResult == NaoExiste && r.Adds == 2 && r.Ha.Count == 1 && r.Ha[0].RemoteAddresses == "192.0.2.1",
            Como(r, e, log));

        // D: tirar falha sempre e a regra continua lá
        r = new Regras { AntesDeTirar = _ => throw Marshal.GetExceptionForHR(NaoExiste)! }; r.Ha.Add(Velha(Nome));
        (e, log) = Escreve(r);
        check("Firewall 0x80070002: a regra antiga nunca sai: erro ao fim de 3 tentativas, sem ciclo, e a nova já bloqueia com o nome provisório",
            e?.GetBaseException().HResult == NaoExiste && r.Removes == 3 && r.Adds == 1 && r.Ha.Count == 2 && log.Count == 1 && log[0].Contains("\"remove\""), Como(r, e, log));

        // E: outro código não se repete
        r = new Regras { AntesDeJuntar = _ => throw Marshal.GetExceptionForHR(Negado)! }; r.Ha.Add(Velha(Nome));
        (e, log) = Escreve(r);
        check("Firewall: outro erro (acesso negado) sai à primeira, com o passo no Log", e?.GetBaseException().HResult == Negado && r.Adds == 1 && r.Ha.Count == 1 && log.Count == 1 && log[0].Contains("\"add\"") && log[0].Contains("0x80070005"),
            Como(r, e, log));

        // O mesmo erro de 5 em 5 segundos (cada volta da proteção) escreve-se uma vez, e volta a escrever-se depois de correr bem
        // (códigos diferentes: o Log já junta por si as linhas iguais seguidas)
        List<string> Falha(int codigo) => Escreve(new Regras { AntesDeJuntar = _ => throw Marshal.GetExceptionForHR(codigo)! }, outraVez: true).Log;
        var repetida = Falha(unchecked((int)0x80004005));
        var depois = new Regras();
        Escreve(depois, outraVez: true);
        var voltou = Falha(unchecked((int)0x80070020));
        check("Firewall: uma regra que falha a cada volta escreve-se uma vez, e outra depois de correr bem", repetida.Count == 0 && SoAFinal(depois) && voltou.Count == 1 && voltou[0].Contains("0x80070020"), $"{repetida.Count} {voltou.Count}");
        check("Firewall 0x80070002: a mensagem é a do Windows, como antes", Marshal.GetExceptionForHR(NaoExiste)!.Message.Contains("0x80070002"), Marshal.GetExceptionForHR(NaoExiste)!.Message);
    }
}
