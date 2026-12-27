using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using SRT.Core;

// Segurar a pasta cfg do CS2 não impede que, vazia, passe ela própria a junção (partilha a escrita, para lá se poderem criar ficheiros).
// O que se escreve ou apaga depois tem de ficar no sítio confirmado ao segurar, nunca onde a junção leva. Sem admin, só com pastas
// inventadas numa pasta temporária.
static class CfgJuncaoTests
{
    static readonly string Texto = Cs2GameState.CfgText(33733, string.Concat(Enumerable.Repeat("0123456789abcdef", 4)));

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-cfgj-" + Guid.NewGuid().ToString("N")[..8]);
        string Cfg(string nome) => Directory.CreateDirectory(Path.Combine(tmp, nome, "game", "csgo", "cfg")).FullName;
        try
        {
            var fora = Cfg("fora");
            var doOutro = Path.Combine(fora, Cs2GameState.CfgName);

            var a = Cfg("a");
            var feita = false;
            var w = Cs2GameState.WriteCfg(a, Texto, out var ea, whenHeld: () => feita = FazJuncao(a, fora));
            check("Cfg do CS2: a pasta vazia que passa a junção já segura não leva a escrita para o outro lado",
                feita && w == Cs2GameState.Wrote.Failed && Directory.GetFileSystemEntries(fora).Length == 0, $"{feita} {w} {ea}");

            // tirar: o ficheiro sai dali, a pasta passa a junção, e do outro lado há um com o mesmo nome
            var b = Cfg("b");
            var escrito = Cs2GameState.WriteCfg(b, Texto, out _);
            if (File.Exists(doOutro)) File.Delete(doOutro);
            File.WriteAllText(doOutro, "do outro lado");
            feita = false;
            var saiu = Cs2GameState.RemoveCfg(b, out var eb, () =>
            {
                File.Move(Path.Combine(b, Cs2GameState.CfgName), Path.Combine(tmp, "tirado.cfg"));
                feita = FazJuncao(b, fora);
            });
            check("Cfg do CS2: e a remoção não apaga o ficheiro do outro lado, nem diz que saiu",
                escrito == Cs2GameState.Wrote.Written && feita && !saiu && File.Exists(doOutro) && File.ReadAllText(doOutro) == "do outro lado", $"{escrito} {feita} {saiu} {eb}");

            // e sem ninguém a mexer, escreve e tira como sempre
            var c = Cfg("c");
            var normal = Cs2GameState.WriteCfg(c, Texto, out _);
            var la = File.Exists(Path.Combine(c, Cs2GameState.CfgName));
            check("Cfg do CS2: numa pasta normal escreve-se e tira-se", normal == Cs2GameState.Wrote.Written && la && Cs2GameState.RemoveCfg(c, out _) && Directory.GetFileSystemEntries(c).Length == 0, $"{normal} {la}");
        }
        finally { try { SRT.Program.DeleteTree(tmp); } catch { } }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] entrada, int tamanho, IntPtr saida, int cabe, out int leu, IntPtr nada);

    /// <summary>Os dois direitos com que se pode pedir a junção: escrever, ou só escrever atributos.</summary>
    internal const uint Escrever = 0x40000000, SoAtributos = 0x100;

    /// <summary>Uma pasta vazia que já existe passa a junção no mesmo sítio, sem a apagar (o que o mklink não faz) e sem admin.</summary>
    internal static bool FazJuncao(string dir, string alvo, uint acesso = Escrever)
    {
        using var h = CreateFileW(dir, acesso, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        if (h.IsInvalid) return false;
        var sub = Encoding.Unicode.GetBytes(@"\??\" + alvo);
        var nome = Encoding.Unicode.GetBytes(alvo);
        var b = new byte[16 + sub.Length + 2 + nome.Length + 2];   // REPARSE_DATA_BUFFER de uma junção
        BitConverter.GetBytes(0xA0000003u).CopyTo(b, 0);
        BitConverter.GetBytes((ushort)(b.Length - 8)).CopyTo(b, 4);
        BitConverter.GetBytes((ushort)sub.Length).CopyTo(b, 10);
        BitConverter.GetBytes((ushort)(sub.Length + 2)).CopyTo(b, 12);
        BitConverter.GetBytes((ushort)nome.Length).CopyTo(b, 14);
        sub.CopyTo(b, 16);
        nome.CopyTo(b, 16 + sub.Length + 2);
        return DeviceIoControl(h, 0x900A4, b, b.Length, IntPtr.Zero, 0, out _, IntPtr.Zero);
    }

    /// <summary>Uma pasta vazia ganha um tag de reparse que não aponta para lado nenhum, como o que o OneDrive põe nas dele, mas de
    /// ninguém (o do OneDrive só o Windows o põe). Sem um filtro que o conheça, o que está lá dentro não se abre: só serve para a pasta.</summary>
    /// <param name="tag">Com o bit 0x20000000, um tag que diz que leva a outro sítio.</param>
    internal static bool PoeTag(string dir, uint tag = 0x00001234)
    {
        using var h = CreateFileW(dir, Escrever, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        if (h.IsInvalid) return false;
        var b = new byte[24 + 4];   // REPARSE_GUID_DATA_BUFFER: tag, tamanho dos dados, reservado, GUID, dados
        BitConverter.GetBytes(tag).CopyTo(b, 0);
        BitConverter.GetBytes((ushort)4).CopyTo(b, 4);
        new Guid("6f1f3c52-0d0b-4a5e-9a35-2b7c1d9e8f40").ToByteArray().CopyTo(b, 8);
        return DeviceIoControl(h, 0x900A4, b, b.Length, IntPtr.Zero, 0, out _, IntPtr.Zero);
    }
}
