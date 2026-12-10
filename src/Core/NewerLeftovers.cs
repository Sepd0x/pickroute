using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SRT.Core;

/// <summary>
/// What a later version (1.3 and up) leaves in Windows that this one never makes, taken away when someone goes back to this
/// version: its network service, its Firewall rules under the app's prefix (blocked on mobile data, other games only through the
/// phone, any new one), the metered mark it put on the phone's connection and the pickroute:// links. Only what is the app's by
/// its exact name and shape; anything else is left as it is. The restores that undo everything (--restore, Remove, Undo system
/// changes) take all of it; the start takes the rules and an orphaned service.
/// </summary>
public static class NewerLeftovers
{
    // ------------------------------------------------------------ The network service

    /// <summary>The later version's Windows service: "PickrouteService", running PickrouteService.exe.</summary>
    public const string ServiceName = AppIds.Name + "Service";
    public const string ServiceExe = ServiceName + ".exe";

    /// <summary>The first version with the service: a main program older than this next to it can't use it.</summary>
    public static readonly Version FirstWithService = new(1, 3);

    /// <summary>What removing the service asks of Windows; the tests pass their own.</summary>
    public interface IServiceControl
    {
        /// <summary>The service's command line (its ImagePath); null when Windows doesn't know the service.</summary>
        string ImagePath(string name);
        /// <summary>Stops it (waiting up to <paramref name="wait"/>) and deletes it. Throws when Windows refuses.</summary>
        void StopAndDelete(string name, TimeSpan wait);
    }

    /// <summary>The program a command line starts: the first word, in quotes or not. Null when there is none.</summary>
    public static string ExeOf(string command)
    {
        var s = command?.TrimStart();
        if (string.IsNullOrEmpty(s)) return null;
        if (s[0] == '"')
        {
            var end = s.IndexOf('"', 1);
            return end > 1 ? s[1..end] : null;
        }
        var sp = s.IndexOf(' ');
        return sp < 0 ? s : s[..sp];
    }

    /// <summary>
    /// Stops and deletes the service when it is the app's (that name, and its program is PickrouteService.exe; a service of another
    /// program under the name is left alone). <paramref name="only"/>: a further say on the service's program path (the start's
    /// <see cref="Orphaned"/>). Null when there is none or it is gone; otherwise what is left, in English as a restore's list.
    /// </summary>
    public static string RemoveService(IServiceControl sc, Func<string, bool> only = null)
    {
        string exe;
        try
        {
            var image = sc.ImagePath(ServiceName);
            if (image == null) return null;
            exe = ExeOf(Environment.ExpandEnvironmentVariables(image));
        }
        catch (Exception ex) { Log.Warn($"The service {ServiceName} couldn't be read: " + ex.Message); return "the service " + ServiceName; }
        if (exe == null || !string.Equals(Path.GetFileName(exe), ServiceExe, StringComparison.OrdinalIgnoreCase)) return null;
        if (only != null && !only(exe)) return null;
        try
        {
            sc.StopAndDelete(ServiceName, TimeSpan.FromSeconds(15));
            Log.Ok($"A later version's network service ({ServiceName}) was stopped and removed.");
            return null;
        }
        catch (Exception ex) { Log.Warn($"The service {ServiceName} couldn't be removed: " + ex.Message); return "the service " + ServiceName; }
    }

    /// <summary>
    /// At the start: the service is left behind when its folder is this copy's (the later version was replaced by this one), has no
    /// app, or has an app older than <see cref="FirstWithService"/>. A later version installed beside this copy keeps its service.
    /// <paramref name="versionOf"/>: the version of the app at a path, null when there is none.
    /// </summary>
    public static bool Orphaned(string serviceExe, string thisExe, Func<string, Version> versionOf)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(serviceExe));
            if (dir == null) return false;
            if (thisExe != null && Installer.SameDir(dir, Path.GetDirectoryName(Path.GetFullPath(thisExe))!)) return true;
            var v = versionOf(Path.Combine(dir, AppIds.ExeName));
            return v == null || v < FirstWithService;
        }
        catch { return false; }
    }

    /// <summary>The version a program file says it is (0.0 when it says none); null when there is no file.</summary>
    public static Version FileVersion(string path)
    {
        if (!File.Exists(path)) return null;
        var info = FileVersionInfo.GetVersionInfo(path);
        return new Version(Math.Max(0, info.FileMajorPart), Math.Max(0, info.FileMinorPart));
    }

    /// <summary>The start, as admin: an orphaned service goes (<see cref="Orphaned"/>). Null when nothing is left.</summary>
    public static string RemoveOrphanedService(IServiceControl sc = null, string thisExe = null) =>
        RemoveService(sc ?? WindowsServices.Instance, exe => Orphaned(exe, thisExe ?? Environment.ProcessPath, FileVersion));

    // ------------------------------------------------------------ Firewall rules

    /// <summary>
    /// The names to remove among <paramref name="remaining"/>: each rule under the app's prefix that this version doesn't write
    /// (<see cref="Firewall.IsLaterRule"/>: "Pickroute - blocked on mobile data (...)", "... only through the phone" of other games,
    /// any new one) once, under its name (its "(updating ...)" copies go with it). Another program's rules are never among them.
    /// </summary>
    public static List<string> LaterRules(IEnumerable<string> remaining) =>
        (remaining ?? []).Where(Firewall.IsLaterRule).Select(Firewall.BaseName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Removes the later version's rules (<see cref="LaterRules"/>), at the start and in every restore. How many; none when the Firewall wasn't read.</summary>
    public static int RemoveLaterRules(FirewallRules remaining, INetworkBroker net)
    {
        if (remaining == null || remaining.Error != null) return 0;
        var names = LaterRules(remaining);
        foreach (var n in names) net.RemoveRule(n);
        if (names.Count > 0) Log.Ok($"A later version's Firewall rules removed: {names.Count}.");
        return names.Count;
    }

    // ------------------------------------------------------------ The metered mark

    /// <summary>What was marked metered: the adapter ("{GUID}"), the Wi-Fi network's name for a hotspot, and what was there before.</summary>
    public sealed record Mark(string Adapter, string Wifi, int? Before);

    /// <summary>The marks to put back, next to settings.json, as the later version writes them.</summary>
    public const string MarksFile = "metered-marks.json";

    /// <summary>Windows' per-adapter cost, as Settings writes it: 2 metered.</summary>
    public const int Metered = 2;

    public const string DusmKey = @"SOFTWARE\Microsoft\DusmSvc\Profiles";

    /// <summary>"{GUID}" as NetworkInterface.Id gives it, braces and all; anything else is no adapter.</summary>
    public static bool AdapterOk(string id) => id is { Length: 38 } && id[0] == '{' && id[^1] == '}' && Guid.TryParseExact(id, "B", out _);

    /// <summary>A Wi-Fi network's name netsh may be given: 1 to 32 printable characters, no quote, no backslash, no space at either end.</summary>
    public static bool WifiOk(string name) =>
        name is { Length: >= 1 and <= 32 } && name.Trim() == name && name.All(c => c >= 0x20 && c != 0x7F && c is not ('"' or '\\')
            && char.GetUnicodeCategory(c) is not (System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.Control
                or System.Globalization.UnicodeCategory.Surrogate or System.Globalization.UnicodeCategory.PrivateUse));

    /// <summary>netsh's arguments that give a hotspot's cost back to Windows' default.</summary>
    public static string WifiBack(string name) => WifiOk(name) ? $"wlan set profileparameter name=\"{name}\" cost=Default" : null;

    /// <summary>What putting a mark back asks of Windows; the tests pass their own.</summary>
    public interface IMeteredSystem
    {
        /// <summary>UserCost of the adapter's "*" profile; null when there is none.</summary>
        int? ReadUserCost(string adapter);
        /// <summary>Writes UserCost (null removes it).</summary>
        void WriteUserCost(string adapter, int? value);
        /// <summary>Restarts Windows' data usage service, so it reads the mark now.</summary>
        void RestartDusm();
        ProcResult Netsh(string args);
    }

    /// <summary>The marks file read back: only marks the later version writes (a valid adapter, a valid Wi-Fi name or none, a before of 0, 1 or none), at most 8.</summary>
    public static List<Mark> Clean(IEnumerable<Mark> marks) =>
        (marks ?? []).Where(m => m != null && AdapterOk(m.Adapter) && (m.Wifi == null || WifiOk(m.Wifi)) && m.Before is null or 0 or 1)
            .DistinctBy(m => (m.Adapter.ToUpperInvariant(), m.Wifi)).Take(8).ToList();

    /// <summary>The marks to put back. As admin only from a folder programs without admin rights can't change, and never through a link.</summary>
    public static List<Mark> ReadMarks(string file)
    {
        try
        {
            if (!File.Exists(file)) return [];
            Paths.LinkFree(file);
            if (Adb.Elevated && Adb.UsersCanWrite(Path.GetDirectoryName(Path.GetFullPath(file))!)) throw new UnauthorizedAccessException("its folder can be changed by programs without admin rights");
            return Clean(Store.Load<List<Mark>>(file, () => []));
        }
        catch (Exception ex) { Log.Warn(MarksFile + " was not read: " + ex.Message); return []; }
    }

    static void SaveMarks(string file, List<Mark> marks)
    {
        try
        {
            if (marks.Count == 0) { if (File.Exists(file)) File.Delete(Paths.NoLink(file)); return; }
            Store.Save(Paths.NoLink(file), marks);
        }
        catch (Exception ex) { Log.Warn(MarksFile + " couldn't be saved: " + ex.Message); }
    }

    /// <summary>
    /// Puts back every mark of <paramref name="file"/>. A USB mark goes back only while it is still the metered mark (someone who
    /// changed it since keeps theirs), to what was there before; a hotspot's goes back to Windows' default. Null when nothing is
    /// left; otherwise what is, in English as a restore's list.
    /// </summary>
    public static string RestoreMarks(IMeteredSystem sys, string file)
    {
        var marks = ReadMarks(file);
        if (marks.Count == 0) return null;
        var left = new List<Mark>();
        var usb = false;
        foreach (var m in marks)
        {
            try
            {
                if (m.Wifi != null)
                {
                    var r = sys.Netsh(WifiBack(m.Wifi));
                    // a network Windows no longer knows has nothing to put back: only the Log says it
                    if (r?.Ok != true) Log.Warn("Metered connection: the hotspot's cost couldn't be put back (" + (r?.Output ?? "no answer").Trim() + ").");
                    continue;
                }
                if (sys.ReadUserCost(m.Adapter) == Metered) { sys.WriteUserCost(m.Adapter, m.Before); usb = true; }
            }
            catch (Exception ex) { Log.Warn("Metered connection: couldn't put the mark back: " + ex.Message); left.Add(m); }
        }
        if (usb) try { sys.RestartDusm(); } catch (Exception ex) { Log.Warn("Metered connection: Windows' data usage service didn't restart: " + ex.Message); }
        SaveMarks(file, left);
        if (left.Count > 0) return "the metered mark on the phone's connection";
        Log.Ok("Metered connection: the phone's connection is back as it was.");
        return null;
    }

    // ------------------------------------------------------------ pickroute:// links

    /// <summary>The links' key, under HKEY_CURRENT_USER.</summary>
    public const string LinkKey = @"Software\Classes\pickroute";

    /// <summary>
    /// The pickroute:// key goes when it starts this copy or an installed one (the app's exe in this folder or the install folders).
    /// Another program's is left. Null = gone or nothing to do; otherwise why not.
    /// </summary>
    public static string RemoveLinks(string exe, RegistryKey root = null, string key = LinkKey)
    {
        try
        {
            using var hk = root == null ? RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default) : null;
            var r = root ?? hk;
            string now;
            using (var k = r.OpenSubKey(key))
            {
                if (k == null) return null;
                using var c = k.OpenSubKey(@"shell\open\command");
                now = c?.GetValue(null) as string;
            }
            if (!OurLink(now, exe)) return null;
            r.DeleteSubKeyTree(key, false);
            Log.Ok("pickroute:// links: removed.");
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>The command starts the app's exe in this copy's folder or in the install folders.</summary>
    public static bool OurLink(string command, string exe)
    {
        try
        {
            if (ExeOf(command) is not string other || exe == null) return false;
            string od = Path.GetDirectoryName(Path.GetFullPath(other))!, ed = Path.GetDirectoryName(Path.GetFullPath(exe))!;
            var name = Path.GetFileNameWithoutExtension(other);
            var ours = string.Equals(Path.GetFileName(other), Path.GetFileName(exe), StringComparison.OrdinalIgnoreCase)
                || AppIds.ProcessNames(Path.GetFileNameWithoutExtension(exe)).Contains(name, StringComparer.OrdinalIgnoreCase);
            return ours && (Installer.SameDir(od, ed) || Installer.IsInstallDir(od));
        }
        catch { return false; }
    }

    // ------------------------------------------------------------ The restores

    /// <summary>A restore's service and metered mark (Guard.RestoreAll): Windows' in the app, the tests' own, or none.</summary>
    public sealed record Undo(Func<string> Service, Func<string> Metered)
    {
        public static readonly Undo Windows = new(() => RemoveService(WindowsServices.Instance), () => RestoreMarks(WindowsMetered.Instance, Paths.File(MarksFile)));
        public static readonly Undo None = new(() => null, () => null);
    }
}

/// <summary>Services by the Service Control Manager: the service's ImagePath read from the registry, stop, delete and restart.</summary>
public sealed class WindowsServices : NewerLeftovers.IServiceControl
{
    public static readonly WindowsServices Instance = new();

    public string ImagePath(string name)
    {
        using var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var k = hk.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
        return k == null ? null : k.GetValue("ImagePath") as string ?? "";
    }

    public void StopAndDelete(string name, TimeSpan wait) => With(name, SERVICE_STOP | SERVICE_QUERY_STATUS | DELETE, svc =>
    {
        Stop(svc, wait);
        if (!DeleteService(svc) && Marshal.GetLastWin32Error() != ERROR_SERVICE_MARKED_FOR_DELETE) throw new Win32Exception();
    });

    /// <summary>Stops the service and starts it again.</summary>
    public static void Restart(string name, TimeSpan wait) => With(name, SERVICE_STOP | SERVICE_START | SERVICE_QUERY_STATUS, svc =>
    {
        Stop(svc, wait);
        if (!StartService(svc, 0, IntPtr.Zero) && Marshal.GetLastWin32Error() != ERROR_SERVICE_ALREADY_RUNNING) throw new Win32Exception();
    });

    static void Stop(IntPtr svc, TimeSpan wait)
    {
        ControlService(svc, SERVICE_CONTROL_STOP, out _);
        var until = DateTime.UtcNow + wait;
        while (QueryServiceStatus(svc, out var st) && st.State != SERVICE_STOPPED && DateTime.UtcNow < until) Thread.Sleep(100);
    }

    static void With(string name, uint access, Action<IntPtr> act)
    {
        var scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var svc = OpenService(scm, name, access);
            if (svc == IntPtr.Zero)
            {
                if (Marshal.GetLastWin32Error() == ERROR_SERVICE_DOES_NOT_EXIST) return;
                throw new Win32Exception();
            }
            try { act(svc); }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    const uint SC_MANAGER_CONNECT = 0x0001, SERVICE_QUERY_STATUS = 0x0004, SERVICE_START = 0x0010, SERVICE_STOP = 0x0020, DELETE = 0x00010000, SERVICE_CONTROL_STOP = 1;
    const uint SERVICE_STOPPED = 1;
    const int ERROR_SERVICE_ALREADY_RUNNING = 1056, ERROR_SERVICE_DOES_NOT_EXIST = 1060, ERROR_SERVICE_MARKED_FOR_DELETE = 1072;

    [StructLayout(LayoutKind.Sequential)]
    struct ServiceStatus { public uint Type, State, Accepted, Win32Exit, ServiceExit, CheckPoint, WaitHint; }

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr OpenSCManager(string machine, string database, uint access);
    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr OpenService(IntPtr scm, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool ControlService(IntPtr service, uint control, out ServiceStatus status);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);
    [DllImport("advapi32.dll", EntryPoint = "StartServiceW", SetLastError = true)]
    static extern bool StartService(IntPtr service, uint argc, IntPtr argv);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool DeleteService(IntPtr service);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool CloseServiceHandle(IntPtr handle);
}

/// <summary>The metered mark in Windows: the registry under HKLM (64-bit view), DusmSvc by the Service Control Manager, netsh from System32.</summary>
public sealed class WindowsMetered : NewerLeftovers.IMeteredSystem
{
    public static readonly WindowsMetered Instance = new();

    static RegistryKey Hklm() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    static string KeyOf(string adapter) =>
        NewerLeftovers.AdapterOk(adapter) ? NewerLeftovers.DusmKey + "\\" + adapter.ToUpperInvariant() + "\\*" : throw new ArgumentException("not an adapter");

    public int? ReadUserCost(string adapter)
    {
        using var hk = Hklm();
        using var k = hk.OpenSubKey(KeyOf(adapter));
        return k?.GetValue("UserCost") is int v ? v : null;
    }

    public void WriteUserCost(string adapter, int? value)
    {
        using var hk = Hklm();
        if (value == null)
        {
            using var k = hk.OpenSubKey(KeyOf(adapter), writable: true);
            k?.DeleteValue("UserCost", throwOnMissingValue: false);
            return;
        }
        using var w = hk.CreateSubKey(KeyOf(adapter), writable: true);
        w.SetValue("UserCost", value.Value, RegistryValueKind.DWord);
    }

    public void RestartDusm() => WindowsServices.Restart("DusmSvc", TimeSpan.FromSeconds(5));

    public ProcResult Netsh(string args) => args == null ? new ProcResult(-1, "not a safe Wi-Fi name") : Proc.Run("netsh", args, 15000).GetAwaiter().GetResult();
}
