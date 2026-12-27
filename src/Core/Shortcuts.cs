using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace SRT.Core;

/// <summary>
/// After closing the app it was hard to find again without the install .exe. The installed copy is in the
/// Start menu for everyone on the PC (and so in Windows search), made again at each start of that copy when it is missing or points
/// elsewhere (installs from before this get it with the update). Install also puts one on your desktop, once: delete it and it stays
/// deleted. Remove takes both away. Only links named Pickroute (or the old name) that point at the installed exe are touched.
/// </summary>
public static class Shortcuts
{
    public const string Name = "Pickroute";
    /// <summary>The old name: a link with it that points at the app is taken away too (none was ever made, but one made by hand is ours).</summary>
    public const string OldName = AppIds.LegacyDisplayName;
    // The Start menu tooltip: no old name in sight
    public const string Description = "Pickroute: CS2 through your phone's mobile data";

    public static string StartMenu(string programs = null) =>
        Path.Combine(programs ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Name + ".lnk");

    public static string Desktop(string desktop = null) =>
        Path.Combine(desktop ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk");

    /// <summary>Only the copy in the install folder gets links (the same rule as its Installed apps entry).</summary>
    public static bool ForThisCopy(string exe, string target = null) =>
        exe != null && (target != null ? Installer.SameDir(Path.GetDirectoryName(exe)!, target) : Installer.IsHome(Path.GetDirectoryName(exe)));

    /// <summary>
    /// At each start of the installed copy: the Start menu link is there and opens this exe. Null = fine (or nothing to do);
    /// otherwise why it couldn't be made.
    /// </summary>
    public static string KeepStartMenu(string exe, string programs = null, string target = null)
    {
        if (!ForThisCopy(exe, target)) return null;
        try
        {
            var link = StartMenu(programs);
            if (File.Exists(link) && SameFile(Target(link), exe)) return null;
            if (!Ours(link, exe)) return null;
            Make(link, exe);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Install: the desktop link, once. Null = made or already there; otherwise why not.</summary>
    public static string AddDesktop(string exe, string desktop = null)
    {
        try
        {
            var link = Desktop(desktop);
            if (File.Exists(link) && SameFile(Target(link), exe)) return null;
            if (!Ours(link, exe)) return null;
            Make(link, exe);
            return null;
        }
        catch (Exception ex)
        {
            Log.Warn("The desktop shortcut couldn't be made: " + ex.Message);
            return ex.Message;
        }
    }

    /// <summary>Remove: the links named Pickroute or the older name in the Start menu and on the desktops that open <paramref name="exe"/>.
    /// Returns how many went. A link someone else made with that name for another program stays.</summary>
    /// <param name="whenRead">Called after a link was read and before it is deleted (the tests).</param>
    public static int RemoveAll(string exe, IEnumerable<string> folders = null, Action whenRead = null)
    {
        folders ??= new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        };
        var n = 0;
        foreach (var dir in folders.Where(d => !string.IsNullOrEmpty(d)))
        {
            var ours = new[] { Name + ".lnk", OldName + ".lnk" }.Where(f => File.Exists(Path.Combine(dir, f))).ToList();
            if (ours.Count == 0) continue;
            try
            {
                // The desktop may be on another disk through a junction: followed once, here. Then the real folder is held, and the link
                // is read and deleted in it (SafeFile), wherever the path leads meanwhile
                using var at = SafeFile.OpenDir(dir);
                using var held = SafeFile.Hold(SafeFile.FinalPath(at) ?? throw new IOException("can't read the folder's real path"));
                foreach (var f in ours)
                {
                    if (!SameFile(Target(Path.Combine(held.Real, f)), exe)) continue;
                    whenRead?.Invoke();
                    if (SafeFile.Delete(held.Real, f)) n++;
                }
            }
            catch (Exception ex) { Log.Warn("A shortcut stayed where it is: " + ex.Message); }
        }
        return n;
    }

    /// <summary>
    /// The link may be written: there is none yet, or it opens a program in the app's own folder (a link of ours to an older exe).
    /// A Pickroute.lnk that opens another program, or one that can't be read, is someone else's and
    /// stays as it is. It is never replaced, so Remove (which only takes links that open the app) never takes it either.
    /// </summary>
    public static bool Ours(string link, string exe)
    {
        if (!File.Exists(link)) return true;
        var target = Target(link);
        if (string.IsNullOrEmpty(target)) return false;
        try
        {
            string td = Path.GetDirectoryName(Path.GetFullPath(target))!, ed = Path.GetDirectoryName(Path.GetFullPath(exe))!;
            // A link to the older install folder's exe is ours too, for the copy installed in the new one
            return Installer.SameDir(td, ed) || (Installer.IsInstallDir(td) && Installer.IsInstallDir(ed));
        }
        catch { return false; }
    }

    public static bool SameFile(string a, string b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Writes a .lnk that opens <paramref name="exe"/> in its folder, with its icon and the description. Made in memory and
    /// written by handle (<see cref="SafeFile.WriteExport"/>): the desktop is a folder other programs can change, so one that goes through
    /// a link is refused (this throws) and nothing is written anywhere else.
    /// <paramref name="arguments"/> and <paramref name="show"/> (the window state, 0 = Windows' default) are those of a link it replaces.</summary>
    public static void Make(string link, string exe, string arguments = null, int show = 0)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        var sl = (IShellLinkW)new ShellLink();
        try
        {
            sl.SetPath(exe);
            sl.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
            sl.SetIconLocation(exe, 0);
            sl.SetDescription(Description);
            if (!string.IsNullOrEmpty(arguments)) sl.SetArguments(arguments);
            if (show != 0) sl.SetShowCmd(show);
            SafeFile.WriteExport(link, Bytes((IPersistStream)sl));
        }
        finally { Marshal.FinalReleaseComObject(sl); }
    }

    /// <summary>What the .lnk file holds.</summary>
    static byte[] Bytes(IPersistStream sl)
    {
        Marshal.ThrowExceptionForHR(CreateStreamOnHGlobal(IntPtr.Zero, true, out var s));
        try
        {
            sl.Save(s, true);
            s.Stat(out var stat, 1 /* STATFLAG_NONAME */);
            var data = new byte[checked((int)stat.cbSize)];
            s.Seek(0, 0, IntPtr.Zero);
            s.Read(data, data.Length, IntPtr.Zero);
            return data;
        }
        finally { Marshal.FinalReleaseComObject(s); }
    }

    [DllImport("ole32.dll")]
    static extern int CreateStreamOnHGlobal(IntPtr mem, bool deleteOnRelease, out IStream stream);

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("00000109-0000-0000-C000-000000000046")]
    interface IPersistStream
    {
        void GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        void Load(IStream s);
        void Save(IStream s, [MarshalAs(UnmanagedType.Bool)] bool clearDirty);
        void GetSizeMax(out long size);
    }

    /// <summary>The program a .lnk opens (null when it can't be read).</summary>
    public static string Target(string link)
    {
        var sl = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)sl).Load(link, 0);
            var sb = new StringBuilder(1024);
            sl.GetPath(sb, sb.Capacity, IntPtr.Zero, 0x4);   // SLGP_RAWPATH
            return sb.Length > 0 ? Environment.ExpandEnvironmentVariables(sb.ToString()) : null;
        }
        catch { return null; }
        finally { Marshal.FinalReleaseComObject(sl); }
    }

    /// <summary>A .lnk's arguments (--tray) and window state (normal, minimized), so a link pointed at another exe keeps them.
    /// (null, 0) when it can't be read.</summary>
    public static (string Args, int Show) Extras(string link)
    {
        var sl = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)sl).Load(link, 0);
            var sb = new StringBuilder(1024);
            sl.GetArguments(sb, sb.Capacity);
            sl.GetShowCmd(out var show);
            return (sb.Length > 0 ? sb.ToString() : null, show);
        }
        catch { return (null, 0); }
        finally { Marshal.FinalReleaseComObject(sl); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
