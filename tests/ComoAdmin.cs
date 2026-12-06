using System.IO;
using System.Security.Principal;
using SRT.Core;

/// <summary>
/// O runner do GitHub corre os testes como administrador. Como admin a app só mexe em pastas que só os admins mudam (a ProgramData
/// que ela própria faz, a pasta de instalação em Program Files): as pastas falsas dos testes nascem assim quando este processo é
/// admin, e normais sem admin (aí a app não exige nada). O que não pode existir num processo admin (um helper ou um cliente sem
/// admin arrancado daqui) diz SALTO com <see cref="Salto"/>.
/// </summary>
static class ComoAdmin
{
    /// <summary>Este processo é admin, como a app o vê (Adb.Elevated: membro dos Administradores no token).</summary>
    public static bool Agora
    {
        get { using var me = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator); }
    }

    /// <summary>
    /// A pasta como uma instalação a sério a tem: como admin, só de admins (Adb.CreateAdminOnly, o mesmo que a app usa na ProgramData;
    /// também passa no Adb.UsersCanWrite como Program Files\Pickroute); sem admin, uma pasta normal. As pastas de cima nascem normais.
    /// </summary>
    public static void Pasta(string dir)
    {
        if (!Agora) { Directory.CreateDirectory(dir); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dir))!);
        if (!Directory.Exists(dir)) Adb.CreateAdminOnly(dir);
    }

    /// <summary>A linha SALTO de uma prova que só corre sem admin.</summary>
    public static void Salto(string nome) => Console.WriteLine($"SALTO {nome} (só sem admin; este processo é admin)");
}
