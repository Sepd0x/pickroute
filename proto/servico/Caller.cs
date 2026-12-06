using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Pickroute.ServiceProto;

public enum Role { None, Reader, Operator }

/// <summary>Who is on the other end of the pipe, read from the Windows token of the connection (never from what the client says).</summary>
public sealed record Caller(string Sid, string Name, uint Pid, int Integrity, bool AppContainer, bool Interactive, bool Admin, bool InOperators)
{
    public const int Medium = 0x2000;

    /// <summary>
    /// What this caller may ask. Nothing below medium integrity (a sandboxed browser, a low box), nothing from an AppContainer (the
    /// modules' sandbox), nothing that didn't log on at this PC's screen. Reading the state is for any of the rest; changing the
    /// network needs the operators' group when the PC has one, any such user otherwise.
    /// </summary>
    public static Role RoleOf(Caller c, bool operatorsGroupExists)
    {
        if (c == null || c.Integrity < Medium || c.AppContainer || !c.Interactive) return Role.None;
        if (!operatorsGroupExists || c.InOperators || c.Admin) return Role.Operator;
        return Role.Reader;
    }

    /// <summary>The operators' group the installer creates (absent: every interactive user operates, as with today's app).</summary>
    public const string OperatorsGroup = "PickrouteProto Operators";

    public static SecurityIdentifier OperatorsSid()
    {
        try { return (SecurityIdentifier)new NTAccount(OperatorsGroup).Translate(typeof(SecurityIdentifier)); }
        catch (IdentityNotMappedException) { return null; }
    }

    static readonly SecurityIdentifier InteractiveSid = new(WellKnownSidType.InteractiveSid, null);
    static readonly SecurityIdentifier AdminsSid = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool ImpersonateNamedPipeClient(SafePipeHandle pipe);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool RevertToSelf();

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenThreadToken(IntPtr thread, uint access, bool openAsSelf, out IntPtr token);

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr h);

    const uint TOKEN_QUERY = 0x0008, TOKEN_DUPLICATE = 0x0002;

    /// <summary>
    /// The caller of a connected pipe: impersonates it on this thread only for as long as it takes to open its token, then reverts.
    /// Null when the token can't be read (the caller is then refused). Never falls back to the service's own token.
    /// </summary>
    public static Caller Of(NamedPipeServerStream pipe, SecurityIdentifier operators)
    {
        var handle = pipe.SafePipeHandle;
        Native.GetNamedPipeClientProcessId(handle, out var pid);
        IntPtr token = IntPtr.Zero;
        Exception revertFailed = null;
        var t = new Thread(() =>
        {
            if (!ImpersonateNamedPipeClient(handle)) return;
            try { if (!OpenThreadToken(GetCurrentThread(), TOKEN_QUERY | TOKEN_DUPLICATE, true, out token)) token = IntPtr.Zero; }
            finally { if (!RevertToSelf()) revertFailed = new InvalidOperationException("RevertToSelf failed"); }
        });
        t.Start();
        t.Join();
        if (revertFailed != null) Environment.FailFast(revertFailed.Message);   // a thread left as the caller must never run on
        if (token == IntPtr.Zero) return null;
        try
        {
            using var id = new WindowsIdentity(token);
            var principal = new WindowsPrincipal(id);
            var groups = id.Groups?.OfType<SecurityIdentifier>().ToHashSet() ?? new();
            return new Caller(
                Sid: id.User?.Value,
                Name: id.Name,
                Pid: pid,
                Integrity: Native.IntegrityRid(token),
                AppContainer: Native.IsAppContainer(token) != false,
                Interactive: principal.IsInRole(InteractiveSid),
                Admin: principal.IsInRole(AdminsSid),
                InOperators: operators != null && principal.IsInRole(operators));
        }
        catch { return null; }
        finally { CloseHandle(token); }
    }
}
