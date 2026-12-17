using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// Conta as linhas "SALTO ..." que a suite escreve (o que depende deste PC e não correu), para o fim dizer quantas foram:
/// um "TUDO OK" com provas saltadas não é o mesmo que um com todas corridas. Só os SALTO da lista curta (<see cref="Permitidos"/>,
/// e no runner do GitHub também <see cref="PermitidosNoRunner"/>) podem ficar; qualquer outro é uma FALHA no fim (<see cref="Fecha"/>).
/// </summary>
sealed class Saltos(TextWriter para, bool noRunner = false) : TextWriter
{
    /// <summary>
    /// Os SALTO que uma corrida neste PC pode ter: provas que precisam de admin ou do modo de programador para criar links. Um nome
    /// novo aqui pede uma razão escrita no commit.
    /// </summary>
    public static readonly string[] Permitidos =
    [
        "Arranque (caminho, admin)",
        "Instalar: cópia preparada",
        "Instalar: link simbólico de teste",
        "Limpeza: link simbólico",
        "SafeFile: apagar um link",
        "SafeFile: não lê por link simbólico",
        "SafeFile: resto que é link",
    ];

    /// <summary>
    /// Só no runner do GitHub (GITHUB_ACTIONS=true): sem utilizador na sessão, sem base extraída na ProgramData e com as animações
    /// do Windows desligadas. Lá também ficam as provas de Env() em Program.cs (sem Steam: "(depende do PC)") e as de
    /// <see cref="ComoAdmin.Salto"/> (o runner é admin).
    /// </summary>
    public static readonly string[] PermitidosNoRunner =
    [
        "Outra conta no UAC",
        ".NET 10: NativeDirSafe com uma pasta extraída real",
        "Saídas: a imagem do diálogo largada",
    ];

    const string MarcaEnv = " (depende do PC)";
    const string MarcaAdmin = " (só sem admin; este processo é admin)";

    readonly StringBuilder _linha = new();
    readonly List<string> _fora = [];
    public int Quantos { get; private set; }

    /// <summary>Os SALTO que não estão na lista curta, pela ordem em que saíram.</summary>
    public IReadOnlyList<string> ForaDaLista => _fora;

    public override Encoding Encoding => para.Encoding;

    public override void Write(char c)
    {
        para.Write(c);
        if (c == '\n') { Conta(_linha.ToString()); _linha.Clear(); }
        else if (c != '\r') _linha.Append(c);
    }

    public override void Flush() => para.Flush();

    void Conta(string linha)
    {
        if (!EUmSalto(linha)) return;
        Quantos++;
        if (!Permitido(linha, noRunner)) _fora.Add(linha["SALTO ".Length..].Trim());
    }

    public static bool EUmSalto(string linha) => linha.StartsWith("SALTO ", StringComparison.Ordinal);

    /// <summary>A linha SALTO é da lista curta: o nome inteiro, seguido de espaço, ":" ou o fim da linha.</summary>
    public static bool Permitido(string linha, bool noRunner)
    {
        if (!EUmSalto(linha)) return false;
        var resto = linha["SALTO ".Length..];
        if (noRunner && (resto.Contains(MarcaEnv, StringComparison.Ordinal) || resto.Contains(MarcaAdmin, StringComparison.Ordinal))) return true;
        foreach (var nome in noRunner ? [.. Permitidos, .. PermitidosNoRunner] : Permitidos)
            if (resto.StartsWith(nome, StringComparison.Ordinal) && (resto.Length == nome.Length || resto[nome.Length] is ' ' or ':')) return true;
        return false;
    }

    /// <summary>O fim da corrida: cada SALTO fora da lista curta vai ao <paramref name="check"/> como FALHA.</summary>
    public void Fecha(Action<string, bool, string> check)
    {
        foreach (var s in _fora.ToArray()) check("SALTO fora da lista curta (tests/Saltos.cs)", false, s);
    }

    /// <summary>A linha antes do veredicto, ou null quando nada foi saltado.</summary>
    public static string Resumo(int quantos) => quantos == 0 ? null : quantos == 1 ? "1 SALTO (não correu neste PC)" : $"{quantos} SALTO (não correram neste PC)";
}
