using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SRT.Core;

/// <summary>
/// Writes and deletes that work on the file's own handle and check where it really is, for folders that programs without admin
/// rights can change (Steam's userdata, Desktop, Downloads). Checking a path and then opening it again by name leaves a gap: in it,
/// an emptied folder can become a link to somewhere else, and the app, as admin, would write or delete there.
/// <list type="bullet">
/// <item>The temporary file is made with CREATE_NEW without following links, and its real place (GetFinalPathNameByHandle) must be
/// the expected one. From then on the folder has a file the app holds open without delete sharing, so it can't be emptied and turned
/// into a link.</item>
/// <item>It is renamed into place through its handle, and its real place is checked once more.</item>
/// <item>A delete opens the file itself (a link is opened as the link, never what it points to), checks its real place, and deletes
/// through that handle.</item>
/// </list>
/// </summary>
public static class SafeFile
{
    /// <summary>Writes <paramref name="data"/> to <paramref name="path"/>; the folder is resolved once, here.</summary>
    public static void Write(string path, byte[] data)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        using var hd = OpenDir(dir);
        Write(FinalPath(hd) ?? throw new IOException("can't read the folder's real path"), Path.GetFileName(path), data);
    }

    /// <summary>
    /// An export to a folder you picked (Desktop, Documents, Pictures): as <see cref="Write(string, byte[])"/>, but the folder must really
    /// be where its path says. A junction on the way (put there by a program without admin rights) would send the file, written as
    /// admin, into a folder only admins can change; it is refused instead, and the caller says to pick another folder.
    /// </summary>
    public static void WriteExport(string path, byte[] data)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        using var hd = OpenDir(dir);
        var real = FinalPath(hd) ?? throw new IOException("can't read the folder's real path");
        if (!Same(real, dir) && !SameOnMappedDrive(real, dir, IsNetworkDrive(dir))) throw new IOException(ExportLinked);
        Write(real, Path.GetFileName(path), data);
    }

    /// <summary>
    /// A folder on a mapped network drive ("Z:\Backups") really is "\\server\share\Backups": the same folder, with the rest of the path
    /// the same. Refused before as "goes through a link". A junction inside the share changes the rest of the path, so it still isn't.
    /// </summary>
    public static bool SameOnMappedDrive(string real, string dir, bool networkDrive)
    {
        if (!networkDrive || real == null || dir == null || !real.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        var root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        var tail = full[root.Length..];
        var r = Path.TrimEndingDirectorySeparator(real);
        return tail.Length == 0 ? r.Count(c => c == '\\') >= 3 : r.EndsWith(@"\" + tail, StringComparison.OrdinalIgnoreCase);
    }

    static bool IsNetworkDrive(string dir)
    {
        try { return Path.GetPathRoot(Path.GetFullPath(dir)) is { Length: > 0 } root && !root.StartsWith(@"\\", StringComparison.Ordinal) && new DriveInfo(root).DriveType == DriveType.Network; }
        catch { return false; }
    }

    public const string ExportLinked = "that folder goes through a link or junction; pick another folder";

    /// <summary>
    /// Writes to <paramref name="rel"/> under <paramref name="realDir"/>, a folder's real path (from GetFinalPathNameByHandle, held
    /// open by the caller). Replaces a file that is there; never writes anywhere else.
    /// </summary>
    public static void Write(string realDir, string rel, byte[] data)
    {
        var path = Path.Combine(realDir, rel);
        var name = Path.GetFileName(path);
        var tmp = path + ".srt-tmp";
        Delete(realDir, rel + ".srt-tmp");   // a leftover (or something put there) is deleted as itself, never opened through a link
        using var h = CreateFileW(tmp, GenericWrite | DeleteAccess | ReadAttributes | WriteDac | WriteOwner, 0, IntPtr.Zero, CreateNew, OpenReparsePoint, IntPtr.Zero);
        if (h.IsInvalid) throw new IOException("couldn't create " + Path.GetFileName(tmp), Marshal.GetHRForLastWin32Error());
        var done = false;
        try
        {
            if (!Same(FinalPath(h), tmp)) throw new IOException(Moved);
            RandomAccess.Write(h, data, 0);
            // On the disk before the rename: Windows keeps the rename, not the data, through a power loss, and the file it replaces
            // (a CS2 config, Steam's localconfig.vdf) would be left as zeros
            RandomAccess.FlushToDisk(h);
            KeepSecurity(path, h);
            Rename(h, path);
            if (!Same(FinalPath(h), path)) throw new IOException(Moved);
            done = true;
        }
        finally { if (!done) Dispose(h); }
    }

    /// <summary>Deletes <paramref name="rel"/> under the real folder <paramref name="realDir"/> if it is there, as itself. False if not.</summary>
    public static bool Delete(string realDir, string rel)
    {
        var path = Path.Combine(realDir, rel);
        using var h = CreateFileW(path, DeleteAccess | ReadAttributes, 7, IntPtr.Zero, OpenExisting, OpenReparsePoint, IntPtr.Zero);
        if (h.IsInvalid) return false;
        if (!Same(FinalPath(h), path)) return false;   // reached through a link: not this folder's file
        return Dispose(h);
    }

    /// <summary>A folder held open (nobody can rename or delete it meanwhile) and its real path, for <see cref="Delete(string, string)"/>.</summary>
    public sealed class Held : IDisposable
    {
        readonly SafeFileHandle _h;
        public string Real { get; }
        internal Held(SafeFileHandle h, string real) { _h = h; Real = real; }
        public void Dispose() => _h.Dispose();
    }

    /// <summary>
    /// Holds a folder that must not be a link itself (a link is refused, not followed). Only what leads to another place is a link: a
    /// real folder kept by OneDrive carries a reparse point too, with a tag that names no other place, and is held like any other.
    /// </summary>
    public static Held Hold(string dir)
    {
        var h = CreateFileW(dir, ListDirectory | ReadAttributes, 3, IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero);
        if (h.IsInvalid) { h.Dispose(); throw new IOException("can't open the folder " + Path.GetFileName(dir)); }
        if (!GetFileInformationByHandleEx(h, FileAttributeTagInfo, out var info, (uint)Marshal.SizeOf<AttributeTag>())
            || ((info.Attributes & ReparsePointAttr) != 0 && (info.ReparseTag & NameSurrogate) != 0) || FinalPath(h) is not string real || !Same(real, dir))
        {
            h.Dispose();
            throw new IOException(Path.GetFileName(dir) + " is a link, or reached through one");
        }
        return new Held(h, real);
    }

    /// <summary>
    /// A folder held open with read sharing only: while the handle lives nobody can rename it, delete it or open it for writing, and
    /// files can still be made inside it. An empty one can still be turned into a link (Windows takes that from a handle that only
    /// writes attributes, which sharing doesn't stop): <see cref="KeepFilled"/> stops that. A link on the way is followed:
    /// <see cref="Held.Real"/> says where it leads. Null when it can't be opened as a folder (a link into the object namespace can't).
    /// </summary>
    public static Held HoldShut(string dir)
    {
        var h = CreateFileW(dir, ListDirectory | ReadAttributes, 1, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        if (h.IsInvalid || !GetFileInformationByHandle(h, out var info) || (info.Attributes & DirectoryAttr) == 0 || FinalPath(h) is not string real)
        {
            h.Dispose();
            return null;
        }
        return new Held(h, real);
    }

    /// <summary>
    /// An empty hidden file in <paramref name="realDir"/> (a folder's real path), held so nobody else can open, move or delete it: while
    /// it lives the folder can't be emptied, so it can't be turned into a link. Windows deletes it when it is let go, also if the app
    /// ends. Null when it can't be made, or isn't in that folder.
    /// </summary>
    public static IDisposable KeepFilled(string realDir)
    {
        var path = Path.Combine(realDir, ".srt-hold-" + Guid.NewGuid().ToString("N"));
        var h = CreateFileW(path, GenericWrite | DeleteAccess | ReadAttributes, 0, IntPtr.Zero, CreateNew, OpenReparsePoint | DeleteOnClose | HiddenAttr, IntPtr.Zero);
        if (!h.IsInvalid && Same(FinalPath(h), path)) return h;
        h.Dispose();
        return null;
    }

    /// <summary>The file is a link (symbolic link, junction or other reparse point). False when it isn't there.</summary>
    public static bool IsReparse(string path)
    {
        using var h = CreateFileW(path, ReadAttributes, 7, IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero);
        return !h.IsInvalid && GetFileInformationByHandle(h, out var info) && (info.Attributes & ReparsePointAttr) != 0;
    }

    /// <summary>Deletes <paramref name="path"/> as itself; the folder is resolved once, here.</summary>
    public static bool Delete(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (!Directory.Exists(dir)) return false;
        using var hd = OpenDir(dir);
        return FinalPath(hd) is string real && Delete(real, Path.GetFileName(path));
    }

    /// <summary>
    /// Opens a file in a folder others can change, to read it as admin: the folder is resolved once (it may be a link, like a Steam
    /// folder moved to another drive), then the file must really be in that folder, not be a link and have only one name. Otherwise a
    /// file only admins can read could be put behind that name and end up somewhere you can read it (a bug report on the Desktop).
    /// </summary>
    /// <param name="realDir">When given, the real path the folder must still have now (read once by the caller): a folder made a
    /// link or junction after the caller's check is refused, not read through.</param>
    public static FileStream OpenRead(string path, string realDir = null)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        using var hd = OpenDir(dir);
        var real = FinalPath(hd) ?? throw new IOException("can't read the folder's real path");
        if (realDir != null && !Same(real, realDir)) throw new IOException(Path.GetFileName(path) + " was not read: its folder was changed into a link");
        var p = Path.Combine(real, Path.GetFileName(path));
        var h = CreateFileW(p, GenericRead, 7, IntPtr.Zero, OpenExisting, OpenReparsePoint, IntPtr.Zero);
        if (h.IsInvalid) { h.Dispose(); throw new FileNotFoundException("not found: " + Path.GetFileName(path)); }
        if (!Same(FinalPath(h), p) || !GetFileInformationByHandle(h, out var info) || (info.Attributes & ReparsePointAttr) != 0 || (info.Attributes & DirectoryAttr) != 0 || info.Links != 1)
        {
            h.Dispose();
            throw new IOException(Path.GetFileName(path) + " was not read: it is a link, or reached through one");
        }
        return new FileStream(h, FileAccess.Read);
    }

    const string Moved = "the folder was changed into a link while the app was writing; nothing was written there";

    /// <summary>
    /// One of <paramref name="paths"/> (files or folders) is a link or junction, or can't be checked. The quick check before the app,
    /// as admin, writes in a folder others can change (Steam's userdata, its config folder); the writes still go by handle.
    /// </summary>
    public static bool Linked(params string[] paths) => paths.Any(Paths.IsLink);

    /// <summary>What the account switch and the CS2 configs say when a Steam folder is a link or junction (one text, beta.12).</summary>
    public const string SteamLinked = "a Steam or CS2 config folder goes through a link or junction; the app only writes to a real folder";

    /// <summary>Where an open file or folder really is, every link on the way resolved, or null.</summary>
    public static string FinalPath(SafeFileHandle h)
    {
        var sb = new StringBuilder(1024);
        var n = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, 0);
        if (n == 0 || n >= sb.Capacity) return null;
        var p = sb.ToString();
        return p.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + p[8..] : p.StartsWith(@"\\?\", StringComparison.Ordinal) ? p[4..] : p;
    }

    /// <summary>The same place (a real path from <see cref="FinalPath"/> against the expected one), case and a last \ aside.</summary>
    public static bool Same(string a, string b) => a != null && b != null &&
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A folder held open without delete sharing: while the handle lives, nobody can rename or delete it. A link on the way is followed
    /// (the caller checks the real path). <paramref name="error"/>: the message when it can't be opened.
    /// </summary>
    public static SafeFileHandle OpenDir(string path, string error = null)
    {
        var h = CreateFileW(path, ListDirectory, 3, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        if (!h.IsInvalid) return h;
        h.Dispose();
        throw new IOException(error ?? "can't open the folder " + Path.GetFileName(path));
    }

    /// <summary>
    /// Renames the open file to <paramref name="target"/> (a full path in its own folder), replacing a file of that name. The path is
    /// looked up again, but that folder holds this open file, which nobody can move or delete, so it can't be emptied and turned into
    /// a link. (A bare name is not used: Windows reads it from the current folder, not the file's.)
    /// </summary>
    static void Rename(SafeFileHandle h, string target)
    {
        var name = Path.GetFileName(target);
        var chars = Encoding.Unicode.GetBytes(target);
        // FILE_RENAME_INFO: ReplaceIfExists (4 bytes, padded to a pointer), RootDirectory (null), FileNameLength, FileName
        var off = 2 * IntPtr.Size;
        var buf = new byte[off + 4 + chars.Length + 2];
        buf[0] = 1;
        BitConverter.GetBytes(chars.Length).CopyTo(buf, off);
        chars.CopyTo(buf, off + 4);
        if (!SetFileInformationByHandle(h, FileRenameInfo, buf, (uint)buf.Length))
            throw new IOException("couldn't put " + name + " in place", Marshal.GetHRForLastWin32Error());
    }

    /// <summary>
    /// The file written in place of <paramref name="path"/> keeps that file's owner and permissions. The new file is made by the app as
    /// admin, so its owner was Administrators and the old file's own permissions were gone: where Steam doesn't let Users write to
    /// userdata, CS2 (as you) could no longer save its config. Read from the old file itself (never through a link, one name only);
    /// a file that isn't there, or can't be read, leaves the new one as Windows made it. An owner the app may not set (another
    /// account's) stays Administrators, with the old permissions; said in the Log.
    /// </summary>
    static void KeepSecurity(string path, SafeFileHandle tmp)
    {
        using var old = CreateFileW(path, ReadControl | ReadAttributes, 7, IntPtr.Zero, OpenExisting, OpenReparsePoint, IntPtr.Zero);
        if (old.IsInvalid || !Same(FinalPath(old), path) || !GetFileInformationByHandle(old, out var info)
            || (info.Attributes & (ReparsePointAttr | DirectoryAttr)) != 0 || info.Links != 1) return;
        if (GetSecurityInfo(old, FileObject, OwnerInfo | DaclInfo, out var owner, out _, out var dacl, out _, out var sd) != 0) return;
        try
        {
            var flags = GetSecurityDescriptorControl(sd, out var control, out _) && (control & DaclProtected) != 0 ? ProtectedDacl : UnprotectedDacl;
            if (SetSecurityInfo(tmp, FileObject, OwnerInfo | DaclInfo | flags, owner, IntPtr.Zero, dacl, IntPtr.Zero) == 0) return;
            var err = SetSecurityInfo(tmp, FileObject, DaclInfo | flags, IntPtr.Zero, IntPtr.Zero, dacl, IntPtr.Zero);
            Log.Warn(err == 0
                ? $"{Path.GetFileName(path)}: kept its permissions, but its owner (another account) couldn't be kept."
                : $"{Path.GetFileName(path)}: its permissions couldn't be kept (error {err}).");
        }
        finally { LocalFree(sd); }
    }

    /// <summary>Marks the open file for deletion (it goes when the handle closes).</summary>
    static bool Dispose(SafeFileHandle h)
    {
        var yes = new byte[] { 1 };
        return SetFileInformationByHandle(h, FileDispositionInfo, yes, 1);
    }

    // BY_HANDLE_FILE_INFORMATION (FILETIMEs are two DWORDs: 4-byte packing)
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct FileInfo
    {
        public uint Attributes;
        public long Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    const uint ReparsePointAttr = 0x400, DirectoryAttr = 0x10;
    const uint NameSurrogate = 0x20000000;   // the tag's bit for "names another place": junctions, symbolic links, mounted disks
    const int FileAttributeTagInfo = 9;
    const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, DeleteAccess = 0x00010000, ReadAttributes = 0x80, ListDirectory = 0x1;
    const uint CreateNew = 1, OpenExisting = 3;
    const uint BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000, DeleteOnClose = 0x04000000, HiddenAttr = 0x2;
    const int FileRenameInfo = 3, FileDispositionInfo = 4;
    const uint ReadControl = 0x00020000, WriteDac = 0x00040000, WriteOwner = 0x00080000;
    const int FileObject = 1;   // SE_FILE_OBJECT
    const uint OwnerInfo = 0x1, DaclInfo = 0x4, ProtectedDacl = 0x80000000, UnprotectedDacl = 0x20000000;
    const ushort DaclProtected = 0x1000;   // SE_DACL_PROTECTED

    [DllImport("advapi32.dll")]
    static extern uint GetSecurityInfo(SafeFileHandle h, int type, uint info, out IntPtr owner, out IntPtr group, out IntPtr dacl, out IntPtr sacl, out IntPtr sd);
    [DllImport("advapi32.dll")]
    static extern uint SetSecurityInfo(SafeFileHandle h, int type, uint info, IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetSecurityDescriptorControl(IntPtr sd, out ushort control, out uint revision);
    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr mem);

    // The file calls of Windows, here once (Steam.PinnedFolder uses them too).
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder path, uint size, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle h, out FileInfo info);

    /// <summary>The file has one name only: not a hard link that also names a file somewhere else (false when it can't be read).</summary>
    internal static bool OneName(SafeFileHandle h) => GetFileInformationByHandle(h, out var info) && info.Links == 1;
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int infoClass, out AttributeTag info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool SetFileInformationByHandle(SafeFileHandle h, int infoClass, byte[] info, uint size);

    /// <summary>FILE_ATTRIBUTE_TAG_INFO, for GetFileInformationByHandleEx(FileAttributeTagInfo).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct AttributeTag { public uint Attributes; public uint ReparseTag; }
}
