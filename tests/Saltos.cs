using System.IO;
using System.Text;

/// <summary>
/// Conta as linhas "SALTO ..." que a suite escreve (o que depende deste PC e não correu), para o fim dizer quantas foram:
/// um "TUDO OK" com provas saltadas não é o mesmo que um com todas corridas.
/// </summary>
sealed class Saltos(TextWriter para) : TextWriter
{
    readonly StringBuilder _linha = new();
    public int Quantos { get; private set; }
    public override Encoding Encoding => para.Encoding;

    public override void Write(char c)
    {
        para.Write(c);
        if (c == '\n') { Conta(_linha.ToString()); _linha.Clear(); }
        else if (c != '\r') _linha.Append(c);
    }

    public override void Flush() => para.Flush();

    void Conta(string linha) { if (EUmSalto(linha)) Quantos++; }

    public static bool EUmSalto(string linha) => linha.StartsWith("SALTO ", StringComparison.Ordinal);

    /// <summary>A linha antes do veredicto, ou null quando nada foi saltado.</summary>
    public static string Resumo(int quantos) => quantos == 0 ? null : quantos == 1 ? "1 SALTO (não correu neste PC)" : $"{quantos} SALTO (não correram neste PC)";
}
