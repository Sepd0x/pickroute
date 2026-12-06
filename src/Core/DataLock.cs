using System.Security.AccessControl;
using System.Security.Principal;

namespace SRT.Core;

/// <summary>
/// The data folder (SRT_Dados) for admins only. Installed in Program Files, it inherited read access for every account on the PC and for
/// Store apps (Users, ALL APPLICATION PACKAGES), and it holds the log (your home IP, Wi-Fi names, Steam logins), settings.json (the
/// last home IP, the phone's IP history) and the two install IDs. Once at each start, as admin, the folder gets its own permissions:
/// Administrators and SYSTEM in full, and you (the account that runs the app) read only, so Settings > Open data folder still opens.
/// What is inside inherits them; the sign-ins folder keeps its own (SessionStore).
/// Only where programs without admin rights can't write (Program Files): elsewhere a link planted inside could make the change land on
/// another folder, so the folder is left as it is.
/// </summary>
public static class DataLock
{
    static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    static readonly SecurityIdentifier SystemSid = new(WellKnownSidType.LocalSystemSid, null);
    const InheritanceFlags All = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
    const FileSystemRights WriteRights = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes
        | FileSystemRights.WriteAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    /// <summary>The account the app runs as (with UAC, the signed-in account).</summary>
    public static SecurityIdentifier Me => WindowsIdentity.GetCurrent().User;

    /// <summary>Owned by Administrators, nothing inherited from above: Administrators and SYSTEM full control, <paramref name="me"/> read.</summary>
    public static DirectorySecurity Acl(SecurityIdentifier me)
    {
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(true, false);
        sec.SetOwner(Admins);
        sec.AddAccessRule(new FileSystemAccessRule(Admins, FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(SystemSid, FileSystemRights.FullControl, All, PropagationFlags.None, AccessControlType.Allow));
        if (me != null && me != Admins && me != SystemSid)
            sec.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.ReadAndExecute, All, PropagationFlags.None, AccessControlType.Allow));
        return sec;
    }

    /// <summary>
    /// Permissions like <see cref="Acl"/>: nothing inherited, owned by Administrators, and nobody but Administrators, SYSTEM and
    /// <paramref name="me"/> may read; <paramref name="me"/> can't write.
    /// </summary>
    public static bool Locked(DirectorySecurity sec, SecurityIdentifier me)
    {
        if (!sec.AreAccessRulesProtected || !Admins.Equals(sec.GetOwner(typeof(SecurityIdentifier)))) return false;
        foreach (FileSystemAccessRule r in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (r.AccessControlType != AccessControlType.Allow) continue;
            var who = r.IdentityReference as SecurityIdentifier;
            if (who == Admins || who == SystemSid) continue;
            if (me == null || who != me || (r.FileSystemRights & WriteRights) != 0) return false;
        }
        return true;
    }

    /// <summary>
    /// Locks <paramref name="dir"/> when it isn't yet. Null when it is locked now (or was), else why it was left as it is: not as admin,
    /// no folder, a folder others can write to (<paramref name="appDir"/>, where the app runs from), or a link in the folder.
    /// </summary>
    public static string Lock(string dir, string appDir, bool elevated, SecurityIdentifier me)
    {
        if (!elevated) return "not as admin";
        if (!Directory.Exists(dir)) return "no folder";
        if (Adb.UsersCanWrite(appDir)) return "the app's folder can be changed without admin rights";
        if (HasLink(dir)) return "a link in the folder";
        var info = new DirectoryInfo(dir);
        if (Locked(info.GetAccessControl(), me)) return null;
        info.SetAccessControl(Acl(me));
        return Locked(info.GetAccessControl(), me) ? null : "the permissions didn't change";
    }

    /// <summary>Once at each start (off the window): the data folder next to the exe.</summary>
    public static string AtStart()
    {
        var why = Lock(Paths.Data, Paths.AppDir, Adb.Elevated, Me);
        Trusted = why == null;
        return why;
    }

    /// <summary>
    /// The data folder is locked (only admins can change settings.json): what it says was written by the app. False until
    /// <see cref="AtStart"/> has run, and for a copy run from a folder others can write to.
    /// </summary>
    public static bool Trusted { get; private set; }

    /// <summary>The folder, or anything in it, is a junction or a link: stops at the first one, before looking inside it.</summary>
    static bool HasLink(string dir)
    {
        if (Paths.IsLink(dir)) return true;
        var opt = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true };
        return new System.IO.Enumeration.FileSystemEnumerable<bool>(dir, (ref System.IO.Enumeration.FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) != 0, opt)
        {
            // never into a link: one found ends the walk above
            ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) == 0,
        }.Any(x => x);
    }
}
