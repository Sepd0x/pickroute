using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Pickroute.ModuleHost.Sandbox;

/// <summary>
/// One AppContainer per module ("Pickroute.Module.&lt;id&gt;"). Its SID is the module's identity for Windows: a folder or a pipe
/// the module may use names this SID; everything else in the user's profile is closed to it. Windows gives each container its
/// own folder (%LOCALAPPDATA%\Packages\&lt;name&gt;\AC), the only place it can write.
/// </summary>
sealed class Container : IDisposable
{
    public string Name { get; }
    public IntPtr Sid { get; private set; }
    public string SidString { get; }
    /// <summary>The container's own folder, where the module keeps its data.</summary>
    public string Folder { get; }

    Container(string name, IntPtr sid)
    {
        Name = name;
        Sid = sid;
        if (!Native.ConvertSidToStringSidW(sid, out var s)) throw Native.Fail("ConvertSidToStringSid");
        SidString = Marshal.PtrToStringUni(s);
        Native.LocalFree(s);
        Folder = FolderOf(SidString);
    }

    public static string NameFor(string moduleId)
    {
        var n = "Pickroute.Module." + moduleId;
        return n.Length <= 64 ? n : n[..64];
    }

    /// <summary>Creates the container the first time, and finds it after that.</summary>
    public static Container Ensure(string moduleId)
    {
        var name = NameFor(moduleId);
        var hr = Native.CreateAppContainerProfile(name, name, "A Pickroute module", IntPtr.Zero, 0, out var sid);
        if (hr == unchecked((int)0x800700B7)) // already exists
            hr = Native.DeriveAppContainerSidFromAppContainerName(name, out sid);
        if (hr != 0) throw new InvalidOperationException($"AppContainer {name}: 0x{hr:X8}");
        return new Container(name, sid);
    }

    /// <summary>Removes the container and its folder (uninstall with "remove its data").</summary>
    public static void Delete(string moduleId) => Native.DeleteAppContainerProfile(NameFor(moduleId));

    static string FolderOf(string sid)
    {
        var hr = Native.GetAppContainerFolderPath(sid, out var p);
        if (hr != 0) throw new InvalidOperationException($"GetAppContainerFolderPath: 0x{hr:X8}");
        var s = Marshal.PtrToStringUni(p);
        Native.CoTaskMemFree(p);
        return s;
    }

    /// <summary>Lets this container read and run a folder (the module's install folder), and nothing above it.</summary>
    public void GrantRead(string dir) => Grant(dir, new SecurityIdentifier(SidString), FileSystemRights.ReadAndExecute);

    public static void Grant(string dir, SecurityIdentifier who, FileSystemRights rights, AccessControlType type = AccessControlType.Allow)
    {
        var di = new DirectoryInfo(dir);
        var sec = di.GetAccessControl();
        sec.AddAccessRule(new FileSystemAccessRule(who, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, type));
        di.SetAccessControl(sec);
    }

    /// <summary>ALL APPLICATION PACKAGES and ALL RESTRICTED APPLICATION PACKAGES: every AppContainer on the PC.</summary>
    public static readonly SecurityIdentifier AllPackages = new("S-1-15-2-1"), AllRestrictedPackages = new("S-1-15-2-2");

    /// <summary>
    /// A deny for the two package groups. Kept to show it does NOT close a folder to an AppContainer (the checks read through
    /// it): Windows lets a container in by the package entries that allow, and a deny for the groups doesn't take that away.
    /// Use <see cref="ClosePackages"/>.
    /// </summary>
    public static void DenyPackages(string dir)
    {
        Grant(dir, AllPackages, FileSystemRights.ReadAndExecute | FileSystemRights.Write, AccessControlType.Deny);
        Grant(dir, AllRestrictedPackages, FileSystemRights.ReadAndExecute | FileSystemRights.Write, AccessControlType.Deny);
    }

    /// <summary>
    /// Closes a folder to every AppContainer, also where Windows' defaults open it (Program Files gives them read): stop
    /// inheriting (the inherited entries become its own) and drop the two package groups. A container is let in only by an
    /// entry that names a package, so with none left it is out. For the app's data folder once modules ship.
    /// </summary>
    public static void ClosePackages(string dir)
    {
        var di = new DirectoryInfo(dir);
        var sec = di.GetAccessControl();
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: true);
        di.SetAccessControl(sec);
        sec = di.GetAccessControl();
        sec.PurgeAccessRules(AllPackages);
        sec.PurgeAccessRules(AllRestrictedPackages);
        di.SetAccessControl(sec);
    }

    public void Dispose()
    {
        if (Sid != IntPtr.Zero) { Native.FreeSid(Sid); Sid = IntPtr.Zero; }
    }
}
