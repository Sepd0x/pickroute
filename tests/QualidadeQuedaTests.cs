using System.Reflection;
using System.Runtime.CompilerServices;
using SRT;
using SRT.Core;

// A linha Connection quality ficava em "Good" durante minutos com o telemóvel sem internet: a medida só se esquecia quando chegava
// um IP novo. Agora esquece-se quando a ligação cai ou fica por verificar, e a linha diz pelo que espera.
static class QualidadeQuedaTests
{
    const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static void Set(object o, string name, object v) => o.GetType().GetField(name, Inst)!.SetValue(o, v);
    static readonly Adapter Telemovel = new() { Index = 9951, Name = "Phone test", Id = "{phone-qualidade-test}", Up = true, IsPhone = true, LocalIp = "192.0.2.40", Gateway = "192.0.2.33" };

    public static void Run(Action<string, bool, string> check)
    {
        var w = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        var linha = new CheckItem { Ok = true, Detail = "Good · 42 ms" };
        var medidas = new List<LinkQuality> { new(8, 0, 42, 5, "4G") };
        Set(w, "_cQuality", linha);
        Set(w, "_quality", medidas);
        Set(w, "_qualityLevel", QualityLevel.Good);
        void Relatorio(GuardReport rep) => typeof(MainWindow).GetMethod("QualityOnReport", Inst)!.Invoke(w, new object[] { rep });

        Relatorio(new GuardReport { Egress = Telemovel, Candidate = Telemovel });
        check("Qualidade: com a ligação de pé a medida fica", linha.Detail == "Good · 42 ms" && linha.Ok == true, linha.Detail);
        Relatorio(new GuardReport { Candidate = Telemovel });
        check("Qualidade: a meio de uma troca (IP por verificar) já não diz Good", linha.Detail == "Waiting for the phone's IP" && linha.Ok == null && medidas.Count == 0, linha.Detail);
        Relatorio(new GuardReport());
        check("Qualidade: sem o telemóvel diz que espera por ele", linha.Detail == "Waiting for the phone" && linha.Ok == null, linha.Detail);
        Relatorio(new GuardReport { Egress = Telemovel, Candidate = Telemovel });
        check("Qualidade: de volta, está a medir até à primeira medida", linha.Detail == "Measuring…" && linha.Ok == null, linha.Detail);
    }
}
