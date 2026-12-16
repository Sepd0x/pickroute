using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Net.Http;
using System.Security.AccessControl;
using System.Security.Principal;

namespace SRT.Core;

/// <param name="WifiConnected">The phone's Wi-Fi is on a network (true), on but on none (false), or the phone doesn't say (null, Android 10 and older).</param>
/// <param name="WifiUnknown">The Wi-Fi reading didn't come back as a value (an adb error, a timeout, an empty answer): WifiOn says nothing.</param>
/// <param name="Brand">ro.product.brand and <paramref name="Android"/> ro.build.version.release: only for the stats' environment report (Telemetry.BrandOf, AndroidOf).</param>
public sealed record PhoneInfo(string Serial, string State, string Model, string Carrier, string NetType, int? Battery, bool WifiOn = false, string WifiSsid = null,
    bool? WifiConnected = null, bool WifiUnknown = false, string Brand = null, string Android = null)
{
    public bool Ready => State == "device";

    public string Summary => State switch
    {
        "device" => string.Join(" · ", new[] { Model, Carrier, NetType, Battery is int b ? $"{b}%" : null }
                        .Where(s => !string.IsNullOrWhiteSpace(s))),
        "unauthorized" => Loc.T("Accept the \"Allow USB debugging\" prompt on your phone screen"),
        "offline" => Loc.T("Phone offline in ADB: unplug and reconnect the cable"),
        _ => State,
    };
}

/// <summary>Controls the Android phone through ADB (USB debugging) to renew the mobile data IP.</summary>
public static class Adb
{
    public const string PlatformToolsUrl = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";

    public static string Find()
    {
        if (!PhoneWork.May("adb")) return null;   // phone features off: no adb is looked for, copied or started
        var candidates = new List<string>
        {
            Path.Combine(Paths.Data, "platform-tools", "adb.exe"),
            Path.Combine(Paths.AppDir, "platform-tools", "adb.exe"),
            Path.Combine(Paths.AppDir, "adb.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", "adb.exe"),
        };
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            if (!string.IsNullOrWhiteSpace(dir)) candidates.Add(Path.Combine(dir.Trim(), "adb.exe"));
        try
        {
            var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(winget))
                foreach (var d in Directory.GetDirectories(winget, "Google.PlatformTools*"))
                    candidates.Add(Path.Combine(d, "platform-tools", "adb.exe"));
        }
        catch { }
        // The app runs as admin: only an adb.exe signed by Google is ever started, and only from a copy in a folder only admins can change.
        foreach (var c in candidates.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // A1: an adb.exe without its two DLLs next to it is never used (the next place may have the whole set)
            if (Elevated && MissingFile(Path.GetDirectoryName(c)!) is string gone)
            {
                if (Skipped.Add(c)) Log.Warn($"Ignored {c}: {gone} isn't next to it.");
                continue;
            }
            if (IsGoogleSigned(c))
            {
                try { return Secure(c); }
                catch (Exception ex) { Log.Warn($"ADB found in {Path.GetDirectoryName(c)} but it couldn't be copied to a safe folder ({ex.Message}). Restart the app; if it repeats, save a bug report (Log page)."); return null; }
            }
            if (Skipped.Add(c)) Log.Warn($"Ignored {c}: it is not signed by Google.");
        }
        return null;
    }

    // ------------------------------------------------------------ The copy that runs

    static readonly string[] AdbFiles = { "adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll" };

    /// <summary>
    /// adb.exe loads its two DLLs from its own folder, and the folders it comes from (Downloads, SRT_Dados, AppData, PATH) are yours to change.
    /// Started from there by an app with admin rights, a program of yours could swap a DLL and run as admin. So the three files are copied to
    /// %ProgramData%\Pickroute\adb, which only admins can change, all three are checked for Google's signature there, and only that copy runs.
    /// Without admin rights (test build) there is nothing to gain and the file found is used as it is.
    /// </summary>
    static string Secure(string adb)
    {
        if (!Elevated) return adb;
        var from = Path.GetDirectoryName(adb)!;
        // A1 (1.1.2): all three or none. An adb.exe alone (planted, or a copy someone moved) started as admin would look for its DLLs
        // in System32 and then in the PATH it inherited, which has folders the user can write to
        if (MissingFile(from) is string gone) throw new InvalidDataException(gone + " missing next to " + adb);
        var root = AppIds.ProgramDataDir;
        var dir = Path.Combine(root, "adb");
        SafeDir(root);
        SafeDir(dir);
        foreach (var name in AdbFiles)
        {
            var src = Path.Combine(from, name);
            var dst = Path.Combine(dir, name);
            if (!File.Exists(src)) throw new InvalidDataException(name + " missing next to " + adb);
            if (File.Exists(dst) && Same(src, dst)) continue;
            var tmp = dst + ".new";
            // The source folder is yours to change: read as itself, never through a link (a file only admins can read must not be
            // copied into a folder everyone can read).
            using (var from1 = SafeFile.OpenRead(src))
            using (var to = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) from1.CopyTo(to);
            try { File.Move(tmp, dst, true); }
            catch (IOException) when (File.Exists(dst)) { File.Delete(tmp); }   // the copy in use (adb server running) stays; it is checked below
        }
        if (!AdminOnly(root) || !AdminOnly(dir)) throw new UnauthorizedAccessException(dir + " can be changed by programs without admin rights");
        var bad = AdbFiles.Select(n => Path.Combine(dir, n)).Where(f => File.Exists(f) && !IsGoogleSigned(f)).ToList();
        foreach (var f in bad) { try { File.Delete(f); } catch { } }   // not left behind where everyone can read it
        var missing = MissingFile(dir);
        if (bad.Count > 0 || missing != null)
            throw new InvalidDataException(bad.Count > 0 ? "not signed by Google: " + string.Join(", ", bad.Select(Path.GetFileName)) : missing + " missing");
        return Path.Combine(dir, "adb.exe");
    }

    /// <summary>A1 (1.1.2): the first of adb.exe and its two DLLs missing in <paramref name="folder"/>, or null when all three are there.</summary>
    public static string MissingFile(string folder) => AdbFiles.FirstOrDefault(n => !File.Exists(Path.Combine(folder, n)));

    /// <summary>
    /// A1 (1.1.2): how adb.exe is started. The app's DLL search lock doesn't pass to its children, so adb runs from its own folder (its
    /// two DLLs are there) with PATH holding only System32: no folder of the user's from the inherited PATH can hand it a DLL.
    /// </summary>
    /// <param name="temp">Its TEMP and TMP (tests). Null: as admin, a "tmp" folder inside adb's own folder, only admins can change it.</param>
    public static void StartIn(System.Diagnostics.ProcessStartInfo psi, string adb, string temp = null)
    {
        psi.WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(adb))!;
        psi.Environment["PATH"] = Environment.SystemDirectory;
        // Your own environment variables (any program of yours can set them) reach an app started as admin. adb reads ANDROID_* and ADB_*
        // (where its server writes its log, its port, its home folder) and writes its log in TEMP: none of them comes from there.
        foreach (var k in psi.Environment.Keys.Where(OwnVariable).ToList()) psi.Environment.Remove(k);
        temp ??= Elevated ? AdminTemp(psi.WorkingDirectory) : null;
        if (temp != null) { psi.Environment["TEMP"] = temp; psi.Environment["TMP"] = temp; }
    }

    /// <summary>An ANDROID_ or ADB_ variable: never passed on to adb.</summary>
    public static bool OwnVariable(string name) =>
        name.StartsWith("ANDROID_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("ADB_", StringComparison.OrdinalIgnoreCase);

    /// <summary>adb's TEMP as admin: "tmp" in its own folder (only admins can change it), made the same way. Its folder when that fails.</summary>
    static string AdminTemp(string adbDir)
    {
        var tmp = Path.Combine(adbDir, "tmp");
        try { SafeDir(tmp); return tmp; }
        catch (Exception ex) { Log.WarnOnce("adb-tmp|", "adb's temporary folder couldn't be made, so it uses its own folder: " + ex.Message); return adbDir; }
    }

    internal static bool Elevated
    {
        get { try { using var id = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; } }
    }

    static bool Same(string a, string b)
    {
        if (new System.IO.FileInfo(a).Length != new System.IO.FileInfo(b).Length) return false;
        using var sa = File.OpenRead(a);
        using var sb = File.OpenRead(b);
        return System.Security.Cryptography.SHA256.HashData(sa).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(sb));
    }

    static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    static readonly SecurityIdentifier SystemSid = new(WellKnownSidType.LocalSystemSid, null);
    static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);
    static readonly SecurityIdentifier OwnerRights = new("S-1-3-4");
    const FileSystemRights WriteRights = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes
        | FileSystemRights.WriteAttributes | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.Delete
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    /// <summary>
    /// Creates the folder for admins only (Users can read and run). Anyone can create folders in %ProgramData%, so one that already
    /// exists and isn't like that (made by someone else first, a link, a file with that name) is moved aside and made again.
    /// The folder is created with its permissions in one step, and never adopted: one that another program made in between (after
    /// the move) fails here instead of being used.
    /// </summary>
    public static void SafeDir(string d)
    {
        if (File.Exists(d) || Paths.IsLink(d) || (Directory.Exists(d) && !AdminOnly(d)))
        {
            var aside = $"{d}.untrusted-{DateTime.Now:yyyyMMdd-HHmmss}";
            if (File.Exists(d)) File.Move(d, aside); else Directory.Move(d, aside);
            Log.Warn($"{d} could be changed by programs without admin rights: moved to {aside} and made again.");
        }
        else if (Directory.Exists(d)) return;
        CreateAdminOnly(d);
        if (!AdminOnly(d)) throw new UnauthorizedAccessException(d + " can be changed by programs without admin rights");
    }

    /// <summary>CreateDirectory with the admin-only permissions in the same call; fails if anything already has that name.</summary>
    public static void CreateAdminOnly(string d)
    {
        var sd = AdminOnlySecurity().GetSecurityDescriptorBinaryForm();
        var h = GCHandle.Alloc(sd, GCHandleType.Pinned);
        try
        {
            var sa = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Descriptor = h.AddrOfPinnedObject() };
            if (!CreateDirectoryW(d, ref sa)) throw new IOException($"Couldn't create {d}", Marshal.GetHRForLastWin32Error());
        }
        finally { h.Free(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SecurityAttributes { public int Length; public IntPtr Descriptor; public bool Inherit; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateDirectoryW(string path, ref SecurityAttributes sa);

    static DirectorySecurity AdminOnlySecurity()
    {
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(true, false);
        sec.SetOwner(Admins);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        sec.AddAccessRule(new FileSystemAccessRule(Admins, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(SystemSid, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
        // Whoever owns a file can change its permissions; this takes that away (files copied in keep only read and run for their owner).
        sec.AddAccessRule(new FileSystemAccessRule(OwnerRights, FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
        return sec;
    }

    /// <summary>Owned by Administrators or SYSTEM, not a link, and nobody else can write, delete or change permissions.</summary>
    public static bool AdminOnly(string d)
    {
        try
        {
            var info = new DirectoryInfo(d);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            var sec = info.GetAccessControl();
            var owner = sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            if (owner != Admins && owner != SystemSid) return false;
            foreach (FileSystemAccessRule r in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (r.AccessControlType != AccessControlType.Allow || (r.FileSystemRights & WriteRights) == 0) continue;
                var who = r.IdentityReference as SecurityIdentifier;
                if (who != Admins && who != SystemSid) return false;
            }
            return true;
        }
        catch { return false; }
    }

    static readonly SecurityIdentifier TrustedInstaller = new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

    static readonly SecurityIdentifier CreatorOwner = new(WellKnownSidType.CreatorOwnerSid, null);

    /// <summary>
    /// Who may write to a folder the app runs from as admin: Administrators, SYSTEM, TrustedInstaller and CREATOR OWNER (which only
    /// stands for the folder's owner, already one of those). Anyone else counts as a writer without admin rights. Before,
    /// only Users, Authenticated Users, Everyone, INTERACTIVE and you did, so a local or domain group given write rights passed.
    /// OWNER RIGHTS counts as trusted: it is the folder's owner, already checked to be Administrators, SYSTEM or TrustedInstaller.
    /// </summary>
    public static bool TrustedWriter(SecurityIdentifier who) =>
        who != null && (who == Admins || who == SystemSid || who == TrustedInstaller || who == CreatorOwner || who == OwnerRights);

    /// <summary>
    /// Programs without admin rights can change the folder: a link, owned by someone other than Administrators, SYSTEM or TrustedInstaller
    /// (an owner can rewrite the permissions), or write rights for anyone else (<see cref="TrustedWriter"/>: Users, Everyone, you,
    /// another group). C:\Program Files\Pickroute passes (TrustedInstaller, SYSTEM, Administrators; CREATOR OWNER is inherit-only).
    /// </summary>
    public static bool UsersCanWrite(string d)
    {
        try
        {
            var info = new DirectoryInfo(d);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
            return UntrustedWriter(info.GetAccessControl());
        }
        catch { return true; }
    }

    /// <summary>
    /// The same for one file (<see cref="UsersCanWrite"/>): a link, or its owner or its own permissions let programs without admin
    /// rights write, delete or re-permission it. A folder that passes can still hold a file given rights of its own. Missing = true.
    /// </summary>
    public static bool UsersCanWriteFile(string f)
    {
        try
        {
            var info = new FileInfo(f);
            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
            return UntrustedWriter(info.GetAccessControl());
        }
        catch { return true; }
    }

    /// <summary>
    /// The permissions themselves (<see cref="UsersCanWrite"/>): an owner other than Administrators, SYSTEM or TrustedInstaller, or a
    /// right to write, delete (also what is inside, a folder's "delete subfolders and files") or re-permission for anyone else
    /// (<see cref="TrustedWriter"/>). A rule only for what is made inside later (inherit-only) doesn't count.
    /// </summary>
    public static bool UntrustedWriter(FileSystemSecurity sec)
    {
        var owner = sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        if (owner != Admins && owner != SystemSid && owner != TrustedInstaller) return true;
        foreach (FileSystemAccessRule r in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (r.AccessControlType != AccessControlType.Allow || (r.FileSystemRights & WriteRights) == 0 || r.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)) continue;
            if (!TrustedWriter(r.IdentityReference as SecurityIdentifier)) return true;
        }
        return false;
    }

    static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Valid Authenticode signature (WinVerifyTrust) whose signer is Google LLC.</summary>
    public static bool IsGoogleSigned(string path)
    {
        try
        {
            if (!Trust.Verify(path)) return false;
#pragma warning disable SYSLIB0057
            using var cert = new System.Security.Cryptography.X509Certificates.X509Certificate2(
                System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return IsGoogleSubject(cert.SubjectName);
        }
        catch { return false; }
    }

    /// <summary>
    /// Valid Authenticode signature embedded in the file (WinVerifyTrust: a chain to a root Windows trusts, no revocation check and no
    /// network, so it works offline; a file signed only through a catalog doesn't pass) whose signer has exactly one Organization,
    /// "Valve Corp." or "Valve Corporation", and Country US: Steam's own DLLs before the Steam helper loads one, and the CS2 lock's cs2.exe.
    /// </summary>
    public static bool IsValveSigned(string path)
    {
        try
        {
            if (!Trust.Verify(path)) return false;
#pragma warning disable SYSLIB0057
            using var cert = new System.Security.Cryptography.X509Certificates.X509Certificate2(
                System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            // Valve signs as "Valve Corp."; "Valve Corporation" too, should a renewed certificate spell it out
            return IsSubject(cert.SubjectName, "Valve Corp.", "US") || IsSubject(cert.SubjectName, "Valve Corporation", "US");
        }
        catch { return false; }
    }

    /// <summary>
    /// The signer's name, read field by field: exactly one Organization, "Google LLC", and one Country, "US". A text match on the
    /// whole name would also take a quoted value that only contains it, such as OU="x, O=Google LLC".
    /// </summary>
    public static bool IsGoogleSubject(System.Security.Cryptography.X509Certificates.X500DistinguishedName name) => IsSubject(name, "Google LLC", "US");

    /// <summary>Exactly one Organization, <paramref name="org"/>, and one Country, <paramref name="country"/> (see <see cref="IsGoogleSubject"/>).</summary>
    public static bool IsSubject(System.Security.Cryptography.X509Certificates.X500DistinguishedName name, string org, string country)
    {
        try
        {
            var rdns = name.EnumerateRelativeDistinguishedNames().ToList();
            if (rdns.Count == 0 || rdns.Any(r => r.HasMultipleElements)) return false;
            List<string> Values(string oid) => rdns.Where(r => r.GetSingleElementType().Value == oid).Select(r => r.GetSingleElementValue()).ToList();
            return Values("2.5.4.10") is [var o] && o == org && Values("2.5.4.6") is [var c] && c == country;
        }
        catch { return false; }
    }

    static class Trust
    {
        static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        [StructLayout(LayoutKind.Sequential)]
        struct FileInfo { public uint cbStruct; [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

        [StructLayout(LayoutKind.Sequential)]
        struct Data
        {
            public uint cbStruct; public IntPtr pPolicyCallbackData; public IntPtr pSIPClientData; public uint dwUIChoice;
            public uint fdwRevocationChecks; public uint dwUnionChoice; public IntPtr pFile; public uint dwStateAction;
            public IntPtr hWVTStateData; public IntPtr pwszURLReference; public uint dwProvFlags; public uint dwUIContext; public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref Data data);

        public static bool Verify(string path)
        {
            var file = new FileInfo { cbStruct = (uint)Marshal.SizeOf<FileInfo>(), pcwszFilePath = path };
            var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo>());
            try
            {
                Marshal.StructureToPtr(file, pFile, false);
                // No UI, no revocation check and no network (works offline), a file.
                var data = new Data { cbStruct = (uint)Marshal.SizeOf<Data>(), dwUIChoice = 2, dwUnionChoice = 1, pFile = pFile, dwProvFlags = 0x10 | 0x1000 };
                return WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data) == 0;
            }
            finally
            {
                Marshal.DestroyStructure<FileInfo>(pFile);
                Marshal.FreeHGlobal(pFile);
            }
        }
    }

    /// <summary>Downloads Google's official platform-tools into the app folder (~7 MB).</summary>
    public static async Task<string> Download(IProgress<string> progress, IProgress<double> percent = null)
    {
        var zip = Paths.NoLink(Path.Combine(Paths.Data, "platform-tools.zip"));
        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) })
        {
            // Read as it arrives, so Phone setup shows how far it is (with no progress, people left Phone setup at this step)
            progress?.Report(SRT.Texts.AdbDownloading(0, null));
            using var res = await http.GetAsync(PlatformToolsUrl, HttpCompletionOption.ResponseHeadersRead);
            res.EnsureSuccessStatusCode();
            var total = res.Content.Headers.ContentLength;
            await using var from = await res.Content.ReadAsStreamAsync();
            await using (var to = new FileStream(zip, FileMode.Create, FileAccess.Write, FileShare.None))
                await CopyWithProgress(from, to, total, progress, percent, DownloadStall);
        }
        progress?.Report(Loc.T(SRT.Texts.AdbUnpacking));
        await Task.Run(() => Extract(zip, Paths.Data));
        try { File.Delete(Paths.NoLink(zip)); } catch { }
        progress?.Report(Loc.T(SRT.Texts.AdbChecking));
        return await Task.Run(Find);
    }

    /// <summary>
    /// How long the download may go without a single byte before it gives up. The 3 minutes of the request only cover the
    /// wait for the answer's first line: a connection left hanging after that (the PC's Wi-Fi moved to the phone's hotspot half way)
    /// kept Phone setup on "Downloading" for good, and it reads nothing else while a download runs.
    /// </summary>
    public static readonly TimeSpan DownloadStall = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Copies the download, telling how far it is at most every 250 ms (and once at the end). <paramref name="stall"/>: gives up
    /// (OperationCanceledException) when no byte comes for that long; null waits for as long as it takes.
    /// </summary>
    public static async Task CopyWithProgress(Stream from, Stream to, long? total, IProgress<string> progress, IProgress<double> percent = null, TimeSpan? stall = null)
    {
        var buf = new byte[81920];
        long got = 0;
        var last = System.Diagnostics.Stopwatch.StartNew();
        int n;
        void Tell()
        {
            progress?.Report(SRT.Texts.AdbDownloading(got, total));
            if (total is long t && t > 0) percent?.Report(Math.Clamp(got * 100.0 / t, 0, 100));
        }
        using var quiet = new CancellationTokenSource();
        async ValueTask<int> Next()
        {
            if (stall is not TimeSpan limit) return await from.ReadAsync(buf);
            quiet.CancelAfter(limit);   // counted again from each read, and only while reading (not while the disk writes)
            var read = await from.ReadAsync(buf, quiet.Token);
            quiet.CancelAfter(Timeout.InfiniteTimeSpan);
            return read;
        }
        while ((n = await Next()) > 0)
        {
            await to.WriteAsync(buf.AsMemory(0, n));
            got += n;
            if (last.ElapsedMilliseconds >= 250) { Tell(); last.Restart(); }
        }
        Tell();
    }

    /// <summary>
    /// Like ZipFile.ExtractToDirectory with overwrite, but every file (and every folder on its way) is checked for links first:
    /// as admin, a junction in place of platform-tools, or a link in place of adb.exe, would otherwise write somewhere else.
    /// </summary>
    /// <para>Only the ADB files the app uses (<see cref="AdbFiles"/> in platform-tools), each up to <see cref="MaxAdbFile"/>: a zip
    /// swapped on the way (a broken server or TLS) can't write settings.json or anything else into SRT_Dados.</para>
    public static void Extract(string zip, string to)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(to));
        using var archive = ZipFile.OpenRead(zip);
        foreach (var e in archive.Entries)
        {
            if (!TakenFromZip(e.FullName)) continue;
            if (e.Length > MaxAdbFile) throw new IOException(e.FullName + " is too big for ADB");
            var dest = Path.GetFullPath(Path.Combine(root, e.FullName));
            if (!dest.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException(e.FullName + " points outside the folder");
            Paths.NoLink(dest, root);
            if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) { Directory.CreateDirectory(dest); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            Paths.NoLink(dest, root);   // the folders just made, too
            // Read up to the limit whatever the zip says its size is
            using (var src = e.Open())
            using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buf = new byte[81920];
                long got = 0;
                int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    got += n;
                    if (got > MaxAdbFile) throw new IOException(e.FullName + " is too big for ADB");
                    fs.Write(buf, 0, n);
                }
            }
        }
    }

    /// <summary>The most one ADB file may be (adb.exe is about 6 MB).</summary>
    public const long MaxAdbFile = 64L * 1024 * 1024;

    /// <summary>A zip entry the app takes: platform-tools/ and one of the ADB files, nothing else.</summary>
    public static bool TakenFromZip(string entry) =>
        entry != null && AdbFiles.Any(f => string.Equals(entry, "platform-tools/" + f, StringComparison.OrdinalIgnoreCase));

    static string _used;

    /// <summary>Tests only: answers every adb call in place of adb.exe (it gets the arguments). Null in the app.</summary>
    public static Func<string, Task<ProcResult>> TestRun { get; set; }

    /// <summary>What adb answers while the phone features are off (PhoneWork): nothing was started.</summary>
    public const string PhoneOff = "Phone features are off, so adb didn't run.";

    /// <param name="always">Cleanup on exit (stop the adb server, turn the phone's data back on): runs with the phone features off too.</param>
    static async Task<ProcResult> Run(string adb, string args, int timeout = 12000, bool always = false)
    {
        if (!always && !PhoneWork.May("adb")) return new ProcResult(-1, PhoneOff);
        if (always && PhoneWork.Probe?.Invoke("adb-cleanup " + args) == false) return new ProcResult(-1, PhoneOff);   // the tests count the cleanup too
        if (NoSerialIn(args)) return new ProcResult(1, NoSerial);   // never "-s  shell …": adb would read "shell" as the serial
        if (TestRun is { } fake) return (await fake(args)) is { } f ? f with { Output = MaskSerial(f.Output, args) } : new ProcResult(-1, "");
        // The copy in %ProgramData%\Pickroute\adb was checked when it was made; adb runs every few seconds, so the folder is checked
        // again each time (programs without admin rights must not have been able to swap a DLL since).
        if (Elevated && !AdminOnly(Path.GetDirectoryName(adb)!))
            return new ProcResult(-1, "The ADB folder can be changed by programs without admin rights, so adb didn't run. Restart the app.");
        _used = adb;
        // adb's server keeps its key in your profile's .android folder and makes it when it's missing: as admin, that folder must be
        // a real place you can write, held shut while adb runs, so nobody can turn it into a link to make files elsewhere as admin
        string homeProblem = null;
        using var home = Elevated ? HoldHome(AndroidHome(), out homeProblem) : null;
        if (homeProblem != null) { Log.WarnOnce("adb-home", homeProblem); return new ProcResult(-1, homeProblem); }
        var r = await Proc.Run(adb, args, timeout, setup: psi => StartIn(psi, adb));
        return r with { Output = MaskSerial(r.Output, args) };
    }

    /// <summary>adb's own folder in your profile (it reads it from Windows, not from a variable the app could change).</summary>
    public static string AndroidHome() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".android");

    /// <summary>
    /// The .android folder held shut for an adb run as admin (<see cref="SafeFile.HoldShut"/>), made when missing. Null with the
    /// reason when it leads where only admins write (a link to a system folder), or isn't a folder, or adbkey or adbkey.pub is a link.
    /// A link to another folder of yours (D:\android) is fine.
    /// </summary>
    public static SafeFile.Held HoldHome(string dir, out string problem)
    {
        problem = "The .android folder in your user folder is a link to a place only admins can change, so adb didn't run. Remove the link and restart the app.";
        try
        {
            if (!Directory.Exists(dir) && !SafeFile.IsReparse(dir)) Directory.CreateDirectory(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problem = "adb's .android folder couldn't be made: " + ex.Message; return null; }
        var held = SafeFile.HoldShut(dir);
        if (held == null) return null;
        if (!UsersCanWrite(held.Real) || SafeFile.IsReparse(Path.Combine(held.Real, "adbkey")) || SafeFile.IsReparse(Path.Combine(held.Real, "adbkey.pub")))
        {
            held.Dispose();
            return null;
        }
        problem = null;
        return held;
    }

    /// <summary>A serial adb can be given: letters, digits and . : - _ only (the same rule as <see cref="PickDevice"/>).</summary>
    public static bool ValidSerial(string serial) => !string.IsNullOrEmpty(serial) && System.Text.RegularExpressions.Regex.IsMatch(serial, @"^[\w.:-]+$");

    /// <summary>
    /// adb's answer, without running it, to a command for a phone whose serial is missing. The phone dropped while a command was on
    /// its way (Change IP read the serial of a phone that had just gone): with "-s  shell svc data disable" adb took "shell" as the
    /// serial and answered "unknown command svc", which the app showed as the phone refusing. Read as gone (<see cref="IsGone"/>).
    /// </summary>
    public const string NoSerial = "error: device not found (no phone serial)";

    /// <summary>The command is for one phone ("-s SERIAL …") but the serial is missing or isn't one.</summary>
    public static bool NoSerialIn(string args) =>
        args != null && args.StartsWith("-s ", StringComparison.Ordinal) && !ValidSerial(args[3..].Split(' ')[0]);

    static readonly System.Text.RegularExpressions.Regex SerialArg = new(@"(?:^|\s)-s\s+(\S+)", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// adb's answer without the phone's serial number: an error ("device 'R58M…' not found") or a timeout repeats the
    /// "-s SERIAL" it was given, and from there it reached the Phone box, a toast, the Log and the bug report. The app never shows it.
    /// </summary>
    public static string MaskSerial(string output, string args)
    {
        var m = SerialArg.Match(args ?? "");
        if (output == null || !m.Success || m.Groups[1].Value.Length < 3) return output;
        return output.Replace(m.Groups[1].Value, "(phone)", StringComparison.Ordinal);
    }

    static readonly System.Text.RegularExpressions.Regex GoneLine = new(@"error: (device .*not found|no devices|device offline|device unauthorized)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>adb couldn't reach the phone at all (the cable came out, or USB debugging dropped): the phone didn't refuse anything.</summary>
    public static bool IsGone(string output) => output != null && GoneLine.IsMatch(output);

    /// <summary><see cref="Cycle"/>'s answer when the phone went away before the command (nothing changed on the phone).</summary>
    public const string Gone = "The phone isn't connected any more (the cable or USB debugging dropped).";

    /// <summary>On exit, and when the phone features are turned off: an adb server started by the app runs
    /// with its admin rights, keeps the adb folder locked and keeps watching USB, so it is stopped. One the app never talked to (Android
    /// Studio's, say) is left alone. Once stopped it isn't stopped again until the app runs adb again.</summary>
    public static void KillOwnServer()
    {
        if (_used is not string adb) return;
        // Off the window thread: Proc.Run's awaits would come back to it, blocked here, and the wait would always run its 4 s
        try { Task.Run(() => Run(adb, "kill-server", 3000, always: true)).Wait(4000); } catch { }
        Interlocked.CompareExchange(ref _used, null, adb);
    }

    /// <summary>The phone's data (or airplane mode) turned off by Change IP and not on again yet: what turns it back on. Null otherwise.</summary>
    public sealed record PendingCommand(string Adb, string Serial, string On);

    static volatile PendingCommand _pendingOn;
    public static PendingCommand PendingOn => _pendingOn;

    /// <summary>
    /// On exit: an app closed in the seconds Change IP has the phone's data (or airplane mode) off sends the command that turns it
    /// back on, so the phone isn't left without mobile data or calls. 6 s at most.
    /// </summary>
    public static void SendPendingOn()
    {
        // The data first, then USB tethering a reset had turned off (ResetUsbTether)
        foreach (var p in new[] { _pendingOn, _pendingTether })
        {
            if (p == null) continue;
            try { Task.Run(() => Run(p.Adb, $"-s {p.Serial} shell {p.On}", 5000, always: true)).Wait(6000); } catch { }
        }
    }

    /// <summary>USB tethering turned off by a reset (ResetUsbTether) and not asked for again yet. Null otherwise.</summary>
    static volatile PendingCommand _pendingTether;
    public static PendingCommand PendingTether => _pendingTether;

    /// <summary>
    /// The phone is back on ADB after the cable dropped while Change IP had its data off (or airplane mode on) and the "on" never got
    /// through: it is sent now. True when it went through (nothing is pending any more). Only for the same phone.
    /// </summary>
    /// <param name="shell">Runs one "adb shell" command on the phone (the tests pass their own).</param>
    public static async Task<bool> ResendPendingOn(string serial, Func<string, Task<ProcResult>> shell = null)
    {
        if (_pendingOn is not { } p || p.Serial != serial) return false;
        shell ??= cmd => Run(p.Adb, $"-s {p.Serial} shell {cmd}", 6000, always: true);
        var r = await shell(p.On);
        if (!r.Ok) return false;
        Interlocked.CompareExchange(ref _pendingOn, null, p);
        return true;
    }

    /// <summary>Remove everything: the adb server of the app's own copy stops, also one left from an earlier start (it holds that folder).</summary>
    public static void StopServer()
    {
        KillOwnServer();
        var copy = Path.Combine(AppIds.ProgramDataDir, "adb", "adb.exe");
        if (File.Exists(copy)) { try { Task.Run(() => Run(copy, "kill-server", 3000, always: true)).Wait(4000); } catch { } }
    }

    /// <summary>The phone says USB tethering is on (rndis, or ncm on newer phones).</summary>
    public static async Task<bool> TetheringOn(string adb, string serial) => await TetherState(adb, serial) == true;

    /// <summary>The same, with null when adb didn't answer (an error, a timeout): not read is not "off".</summary>
    public static async Task<bool?> TetherState(string adb, string serial)
    {
        var r = await Run(adb, $"-s {serial} shell getprop sys.usb.state", 6000);
        if (r.Code != 0) return null;
        var on = TetherInUsbState(r.Output);
        if (on) TetherBack(serial);
        return on;
    }

    /// <summary>
    /// USB tethering is on again on this phone (seen or asked for): a reset's pending "on" is done. It stayed forever when the reset's
    /// own retries failed, and closing the app hours later put the phone back on tethering after you had turned it off.
    /// </summary>
    public static void TetherBack(string serial)
    {
        if (_pendingTether is { } p && p.Serial == serial) Interlocked.CompareExchange(ref _pendingTether, null, p);
    }

    /// <summary>
    /// sys.usb.state with USB tethering on: "rndis,adb" on most phones, "ncm,adb" on newer ones (looking only for rndis
    /// missed tethering that was on).
    /// </summary>
    public static bool TetherInUsbState(string state) =>
        System.Text.RegularExpressions.Regex.IsMatch(state ?? "", @"(^|[,\s])(rndis|ncm)([,\s]|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>An IPv4 address of the phone on one of its sharing interfaces: USB tethering (rndis, ncm, usb) or Wi-Fi (wlan, swlan, ap).</summary>
    public sealed record PhoneAddress(string Interface, string Ip, bool Wifi);

    static readonly System.Text.RegularExpressions.Regex AddrLine = new(@"^\s*\d+:\s+([\w.-]+)(?:@\S+)?\s+inet\s+(\d{1,3}(?:\.\d{1,3}){3})/\d+",
        System.Text.RegularExpressions.RegexOptions.Multiline);
    static readonly System.Text.RegularExpressions.Regex UsbIface = new(@"^(rndis|ncm|usb)\d+$");
    static readonly System.Text.RegularExpressions.Regex WifiIface = new(@"^(wlan|swlan|ap|softap)\d+$");

    /// <summary>
    /// "ip -4 -o addr show" on the phone: its addresses on the interfaces it shares its connection through. The mobile data ones
    /// (rmnet, ccmni) and the rest are left out. When the PC's adapter has one of these as its gateway, the PC goes through the phone.
    /// </summary>
    public static List<PhoneAddress> ParseAddresses(string output)
    {
        var list = new List<PhoneAddress>();
        foreach (System.Text.RegularExpressions.Match m in AddrLine.Matches(output ?? ""))
        {
            var iface = m.Groups[1].Value;
            var ip = m.Groups[2].Value;
            if (!System.Net.IPAddress.TryParse(ip, out _)) continue;
            if (UsbIface.IsMatch(iface)) list.Add(new(iface, ip, false));
            else if (WifiIface.IsMatch(iface)) list.Add(new(iface, ip, true));
        }
        return list;
    }

    /// <summary>The phone's addresses on its sharing interfaces (<see cref="ParseAddresses"/>); null when adb doesn't answer (an error,
    /// a timeout), so a read that failed isn't taken for a phone with no addresses.</summary>
    public static async Task<List<PhoneAddress>> SharingAddresses(string adb, string serial)
    {
        var r = await Run(adb, $"-s {serial} shell ip -4 -o addr show", 6000);
        return r.Code == 0 ? ParseAddresses(r.Output) : null;
    }

    /// <summary>
    /// B10 (1.1.2): the phone among "adb devices"' lines: a device ready ("device") first, then one in any other state (unauthorized,
    /// offline), never an emulator (Android Studio's "emulator-5554" can't share a connection with the PC; with one listed first, the app
    /// read its Wi-Fi and sent Change IP's commands to it). Null when there is none. The serial must be letters, digits and . : - _ only.
    /// </summary>
    public static (string Serial, string State)? PickDevice(string output)
    {
        var found = (output ?? "").Split('\n').Select(l => l.Trim())
            .Where(l => l.Contains('\t') && !l.StartsWith("List of", StringComparison.Ordinal))
            .Select(l => l.Split('\t')).Where(p => p.Length >= 2)
            .Select(p => (Serial: p[0].Trim(), State: p[1].Trim()))
            .Where(d => System.Text.RegularExpressions.Regex.IsMatch(d.Serial, @"^[\w.:-]+$") && !d.Serial.StartsWith("emulator-", StringComparison.OrdinalIgnoreCase))
            .ToList();
        return found.Count == 0 ? null : found.FirstOrDefault(d => d.State == "device") is { Serial: not null } ready ? ready : found[0];
    }

    /// <param name="before">B11 (1.1.2): the last read. When "adb devices" times out (an adb server that hangs), nothing is known: the
    /// last read stays instead of "no phone", which lifted the block that the phone's Wi-Fi being on had put in place. The same for an
    /// adb that exits with an error and no list (another program holds its port 5037: "cannot connect to daemon"): not "no phone",
    /// which sent Phone setup to USB debugging; with no read before it, null, as for an adb that didn't start.</param>
    public static async Task<PhoneInfo> Status(string adb, PhoneInfo before = null)
    {
        var r = await Run(adb, "devices", 15000);
        if (r.Code == -1) return null;
        if (r.Code == -2 && before != null) return before;
        if (r.Code > 0 && !(r.Output ?? "").Contains("List of devices attached", StringComparison.Ordinal)) return before;
        var pick = PickDevice(r.Output);
        if (pick == null) return new PhoneInfo(null, "none", null, null, null, null);
        var (serial, state) = pick.Value;
        if (state != "device") return new PhoneInfo(serial, state, null, null, null, null);

        // One shell for everything (every 10 s; in a match the 2 s check reads only the Wi-Fi, WifiOnly): model, carrier, network, brand, Android version, battery | Wi-Fi on,
    // Wi-Fi network. The battery is last: when its grep finds nothing, no line before it moves.
        var q = await Run(adb, $"-s {serial} shell \"getprop ro.product.model; getprop gsm.operator.alpha; getprop gsm.network.type; getprop ro.product.brand; getprop ro.build.version.release; dumpsys battery | grep -m1 level; " +
            "echo ---; settings get global wifi_on; cmd wifi status 2>/dev/null | grep -m1 -i 'connected'\"");
        return ParseStatus(serial, state, q.Output);
    }

    /// <summary>
    /// Worth restarting adb's server once: it lists the phone as offline, or lists nothing while the phone, seen ready on ADB earlier in
    /// this session, is still on the cable (Windows sees it on USB, or its tethering adapter is up). After the phone switched its USB mode
    /// (a call, tethering turned off and on) adb could keep a dead connection to it until its server started again. Once per drop
    /// (<paramref name="tried"/>), never in the middle of Change IP (<paramref name="busy"/>), never for unauthorized: a new server would
    /// only close the phone's Allow question while you read it.
    /// </summary>
    public static bool RestartWorth(string state, bool cableSeen, bool seenBefore, bool tried, bool busy = false) =>
        !tried && !busy && (state == "offline" || (state == "none" && cableSeen && seenBefore));

    /// <summary>Stops adb's server and starts it again, then reads the phone (<see cref="Status"/>). Null when adb didn't answer.</summary>
    public static async Task<PhoneInfo> RestartServer(string adb, PhoneInfo before = null)
    {
        await Run(adb, "kill-server", 5000);
        await Run(adb, "start-server", 15000);
        return await Status(adb, before);
    }

    /// <summary>
    /// The Wi-Fi only, for the 2 s check in a match: one light shell to the phone already seen, without "adb devices" and
    /// without the model, carrier, network and battery (those stay as the last full read had them; the 10 s tick reads them again).
    /// Null when the answer isn't one (the cable came out, an adb error, a timeout): the caller then does the full <see cref="Status"/>.
    /// </summary>
    public static async Task<PhoneInfo> WifiOnly(string adb, PhoneInfo before)
    {
        if (before?.Ready != true) return null;
        var q = await Run(adb, $"-s {before.Serial} shell \"echo ---; settings get global wifi_on; cmd wifi status 2>/dev/null | grep -m1 -i 'connected'\"", 6000);
        var (on, ssid, connected) = ParseWifi(q.Output);
        return on == null ? null : before with { WifiOn = on == true, WifiSsid = ssid, WifiConnected = on == true ? connected : false, WifiUnknown = false };
    }

    /// <summary>
    /// The phone's read: the Wi-Fi only when asked and the phone was ready (<see cref="WifiOnly"/>), the full <see cref="Status"/>
    /// otherwise or when the light one got no answer. Full says which one it was.
    /// </summary>
    public static async Task<(PhoneInfo Info, bool Full)> Read(string adb, PhoneInfo before, bool wifiOnly) =>
        wifiOnly && await WifiOnly(adb, before) is { } light ? (light, false) : (await Status(adb, before), true);

    /// <summary>
    /// The status shell's answer. With no "---" it isn't the answer (an adb error, a timeout: the cable came out between "adb devices"
    /// and this): nothing is read from it, so an error never shows as the phone's model, and the Wi-Fi is unknown (kept as before).
    /// </summary>
    public static PhoneInfo ParseStatus(string serial, string state, string output)
    {
        var all = (output ?? "").Replace("\r", "").Split('\n');
        var cut = Array.FindIndex(all, l => l.Trim() == "---");
        var lines = (cut >= 0 ? all[..cut] : Array.Empty<string>()).Select(l => l.Trim()).ToArray();
        string L(int i) => i < lines.Length ? lines[i] : null;
        int? battery = null;
        var lv = L(5);
        if (lv != null && int.TryParse(lv.Replace("level:", "").Trim(), out var b)) battery = b;
        var carrier = L(1)?.Split(',').FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
        var net = L(2)?.Split(',').FirstOrDefault(s => !string.IsNullOrWhiteSpace(s) && s != "Unknown");
        // Not q.Ok: with Wi-Fi off the last grep finds nothing and the shell exits 1, though the answer is right (seen on a Samsung, 29 Oct).
        // An adb error has no "---", so ParseWifi still gives unknown for it.
        var (wifiOn, ssid, connected) = ParseWifi(output);
        return new PhoneInfo(serial, state, L(0), carrier, PrettyNet(net), battery, wifiOn == true, ssid, wifiOn == true ? connected : false, wifiOn == null, L(3), L(4));
    }

    /// <summary>
    /// The Wi-Fi part of the status shell (after "---"): "settings get global wifi_on", then the "connected" line of "cmd wifi status".
    /// On only for 1 or 2 (Settings.Global.WIFI_ON: on, on in airplane mode), off for 0 or 3. Anything else (an adb error, a timeout,
    /// an empty answer that leaves the next line first, no "---") is unknown: null, and the caller keeps what it had.
    /// </summary>
    public static (bool? On, string Ssid, bool? Connected) ParseWifi(string output)
    {
        if (output == null) return (null, null, null);
        var all = output.Replace("\r", "").Split('\n');
        var cut = Array.FindIndex(all, l => l.Trim() == "---");
        if (cut < 0 || cut + 1 >= all.Length) return (null, null, null);
        var first = all[cut + 1].Trim();
        bool? on = first switch { "1" or "2" => true, "0" or "3" => false, _ => null };
        if (on != true) return (on, null, on == false ? false : null);
        var rest = string.Join("\n", all[(cut + 2)..]);
        var m = System.Text.RegularExpressions.Regex.Match(rest, "(?<!not )connected to \"?([^\"\r\n]+)\"?", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        // "Wifi is not connected": the radio is on (Samsung turns it on by itself to scan), but tethering is still on mobile data.
        bool? connected = m.Success ? true : rest.Contains("not connected", StringComparison.OrdinalIgnoreCase) ? false : null;
        return (true, m.Success ? m.Groups[1].Value.Trim() : null, connected);
    }

    /// <summary>
    /// The Wi-Fi state the app acts on: an unknown reading keeps the one before, and "on" only counts on the second reading in a row
    /// (one stray answer must not block servers and CS2; the home IP check is still the third barrier). Off counts at once. The
    /// reading kept is known only when the one before was: with none, WifiUnknown stays and the Wi-Fi off it shows confirms nothing.
    /// </summary>
    public static PhoneInfo SteadyWifi(PhoneInfo now, PhoneInfo before, ref int onReads)
    {
        if (now?.Ready != true) { onReads = 0; return now; }
        var wasOn = before?.Ready == true && before.WifiOn;
        if (now.WifiUnknown)
            return before?.Ready == true ? now with { WifiOn = before.WifiOn, WifiSsid = before.WifiSsid, WifiConnected = before.WifiConnected, WifiUnknown = before.WifiUnknown } : now;
        if (!now.WifiOn) { onReads = 0; return now; }
        onReads++;
        return wasOn || onReads >= 2 ? now : now with { WifiOn = false, WifiSsid = null, WifiConnected = false };
    }

    static string PrettyNet(string t) => t?.ToUpperInvariant() switch
    {
        null or "" => null,
        "NR" or "NR_SA" or "NR_NSA" => "5G",
        "LTE" or "LTE_CA" => "4G",
        "HSPA" or "HSPAP" or "HSDPA" or "HSUPA" or "UMTS" => "3G",
        "EDGE" or "GPRS" => "2G",
        var x => x,
    };

    public enum Method { MobileData, Airplane }

    /// <summary>The start of <see cref="Cycle"/>'s answer when the phone refused to turn data off (nothing changed on the phone).</summary>
    public const string Refused = "The phone refused the command: ";

    /// <summary>
    /// Turns the phone's data connection off and on again. USB tethering stays on. Returns the error (null when it worked) and the
    /// method really used: where "svc data" is missing it falls back to airplane mode, unless <paramref name="allowAirplane"/> is
    /// false (the phone's hotspot: airplane mode would drop it, and the PC with it).
    /// </summary>
    /// <param name="shell">Runs one "adb shell" command on the phone (the tests pass their own).</param>
    /// <param name="ct">Cancel: the time off is cut short, but "on" is always sent. With the phone gone (cable out) it is tried once more, not for 20 s.</param>
    /// <param name="shellOn">Runs the "on" command (the tests pass their own; by default as <paramref name="shell"/>, but also with the phone features off).</param>
    public static async Task<(string Error, Method Used)> Cycle(string adb, string serial, Method method, int offSeconds, bool allowAirplane = true, Func<string, Task<ProcResult>> shell = null,
        CancellationToken ct = default, Func<string, Task<ProcResult>> shellOn = null)
    {
        // No phone to send it to: nothing is sent, and it says the phone isn't connected (it never refused anything)
        if (!ValidSerial(serial)) return (Gone, method);
        // "On" is sent even if the phone features were turned off while the data was off: the phone is never left without data
        shellOn ??= shell ?? (cmd => Run(adb, $"-s {serial} shell {cmd}", always: true));
        shell ??= cmd => Run(adb, $"-s {serial} shell {cmd}");
        string off, on;
        // Airplane mode not allowed (the hotspot): data off and on instead, whatever was asked
        if (method == Method.Airplane && !allowAirplane) method = Method.MobileData;
        if (method == Method.Airplane)
        {
            off = "cmd connectivity airplane-mode enable";
            on = "cmd connectivity airplane-mode disable";
        }
        else
        {
            off = "svc data disable";
            on = "svc data enable";
        }
        var r1 = await shell(off);
        // The phone went away (not "refused"): no fallback to airplane mode, nothing changed on the phone
        if (!r1.Ok && IsGone(r1.Output)) return (Gone, method);
        if (!r1.Ok || r1.Output.Contains("Exception") || r1.Output.Contains("not found"))
        {
            // On some Android versions "svc data" is not available: try airplane mode.
            // (its "on" the same as this one's, sent also with the phone features off: airplane mode was left on)
            if (method == Method.MobileData && allowAirplane) return await Cycle(adb, serial, Method.Airplane, offSeconds, shell: shell, ct: ct, shellOn: shellOn);
            return (Refused + r1.Output, method);
        }
        // Until "on" goes through, closing the app sends it on the way out (SendPendingOn), and so does the phone coming back (ResendPendingOn)
        var mine = new PendingCommand(adb, serial, on);
        _pendingOn = mine;
        var sent = false;
        try
        {
            try { await Task.Delay(TimeSpan.FromSeconds(offSeconds), ct); } catch (OperationCanceledException) { }
            // Turning data or airplane mode off can drop USB tethering, and ADB with it, for a few seconds: keep trying for about 20 s.
            var r2 = await shellOn(on);
            for (var i = 0; i < 4 && !r2.Ok && !(ct.IsCancellationRequested && i > 0 && IsGone(r2.Output)); i++)
            {
                await Task.Delay(5000);
                r2 = await shellOn(on);
            }
            if (!r2.Ok) return ("Turned data off but could not turn it back on: " + r2.Output + " (turn it on manually on the phone)", method);
            sent = true;
            return (null, method);
        }
        // The cable out for longer than the 20 s: "on" stays pending, or airplane mode (which leaves mobile_data at 1, so nothing
        // else turns it off) stayed on for good
        finally { if (sent) Interlocked.CompareExchange(ref _pendingOn, null, mine); }
    }

    /// <summary>Turns off the phone's Wi-Fi so tethering uses mobile data.</summary>
    public static Task<ProcResult> DisableWifi(string adb, string serial) =>
        Run(adb, $"-s {serial} shell svc wifi disable");

    /// <summary>
    /// What the app turns on and off so the phone shares mobile data: Wi-Fi off (not on the hotspot, it would stop it), and mobile data
    /// on unless the phone says it is on (a phone that came with data off lost Wi-Fi and was left with no internet, stuck on
    /// "Checking the phone's IP…"). "svc data enable" changes nothing when data is already on, so an unknown state turns it on too.
    /// </summary>
    public static (bool WifiOff, bool DataOn) PhoneNetSteps(bool wifiOn, bool? dataOn, bool hotspot) => (wifiOn && !hotspot, dataOn != true);

    /// <summary>"settings get global mobile_data" (Settings.Global "mobile_data", read the same way as wifi_on): 1 on, 0 off, anything else unknown.</summary>
    public static bool? ParseMobileData(string output) => output?.Trim() switch { "1" => true, "0" => false, _ => null };

    /// <summary>Whether mobile data is on in the phone's settings (null: the phone didn't say).</summary>
    public static async Task<bool?> MobileDataOn(string adb, string serial)
    {
        var r = await Run(adb, $"-s {serial} shell settings get global mobile_data", 6000);
        return r.Ok ? ParseMobileData(r.Output) : null;
    }

    /// <summary>Turns mobile data on (the "on" half of <see cref="Cycle"/>).</summary>
    public static Task<ProcResult> EnableData(string adb, string serial) =>
        Run(adb, $"-s {serial} shell svc data enable");

    /// <summary>Asks Android to turn on USB tethering (may not work on every model).</summary>
    public static async Task<ProcResult> EnableUsbTether(string adb, string serial)
    {
        var r = await Run(adb, $"-s {serial} shell svc usb setFunctions rndis");
        if (r.Ok) TetherBack(serial);
        return r;
    }

    public enum TetherStep { AlreadyOn, Ask, Reset }

    /// <summary>
    /// What a request for USB tethering does. Windows sees the phone's adapter and the phone says tethering is on: left alone, since
    /// asking again resets the phone's USB link. Unless nothing came through it (<paramref name="nothingThrough"/>): after the cable
    /// drops and comes back the adapter can be there, the phone still in tethering mode, and no internet through it; asking for the
    /// same mode changes nothing then, so it is turned off and on (<see cref="ResetUsbTether"/>). Anything else asks for it.
    /// </summary>
    public static TetherStep TetherAsk(bool windowsSeesIt, bool phoneSaysOn, bool nothingThrough) =>
        !windowsSeesIt || !phoneSaysOn ? TetherStep.Ask : nothingThrough ? TetherStep.Reset : TetherStep.AlreadyOn;

    /// <summary>
    /// USB tethering off and on again, as in the phone's settings: the USB mode goes to charging only, then back to tethering.
    /// Changing the mode drops ADB for a few seconds, so the second half is tried for about 20 s, as Cycle's "on". A phone already
    /// gone gets nothing (the first half says so). The answer of the last command sent.
    /// </summary>
    /// <param name="shell">Runs one "adb shell" command on the phone (the tests pass their own).</param>
    public static async Task<ProcResult> ResetUsbTether(string adb, string serial, Func<string, Task<ProcResult>> shell = null, Func<int, Task> wait = null)
    {
        if (!ValidSerial(serial)) return new ProcResult(1, NoSerial);
        shell ??= cmd => Run(adb, $"-s {serial} shell {cmd}");
        wait ??= ms => Task.Delay(ms);
        var off = await shell("svc usb setFunctions");
        if (!off.Ok && IsGone(off.Output)) return off;
        // Until tethering is asked for again, closing the app asks for it on the way out (SendPendingOn): a Quit in these seconds
        // left the phone on charging only
        var mine = new PendingCommand(adb, serial, "svc usb setFunctions rndis");
        _pendingTether = mine;
        ProcResult on = null;
        try
        {
            await wait(2000);
            on = await shell("svc usb setFunctions rndis");
            for (var i = 0; i < 4 && !on.Ok; i++)
            {
                await wait(5000);
                on = await shell("svc usb setFunctions rndis");
            }
            return on;
        }
        finally { if (on?.Ok == true) Interlocked.CompareExchange(ref _pendingTether, null, mine); }
    }
}
