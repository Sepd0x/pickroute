using System.ComponentModel;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;

namespace SRT.Core;

/// <summary>What Update was doing when it failed: asking GitHub, downloading, checking the signature and SHA-256, putting the exe in place,
/// starting it (asking Windows whether it may start counts as that).</summary>
public enum UpdateStep { Unknown, Search, Download, Check, Swap, Start }

/// <summary>Why an update failed, as far as the error tells. <see cref="Other"/>: nothing here fits, so the error's own words are shown.</summary>
public enum UpdateFailKind { Other, Unreachable, GithubAnswer, DownloadStopped, DiskFull, FileBlocked, NotVerified, WindowsRefused, RollbackFailed }

/// <summary>
/// Sorts an update's error into a <see cref="UpdateFailKind"/>. Update showed the error as it came ("A task was canceled." when GitHub
/// took over 20 s), and the Log had no more than that. Only what the error proves counts: the rest is <see cref="UpdateFailKind.Other"/>.
/// </summary>
public static class UpdateFailure
{
    const string StepKey = "Pickroute.UpdateStep";

    /// <summary>Writes on the exception which step it came from (the first one to say so wins) and gives it back.</summary>
    public static T Mark<T>(T ex, UpdateStep step) where T : Exception
    {
        if (StepOf(ex) == UpdateStep.Unknown) ex.Data[StepKey] = step;
        return ex;
    }

    static bool Note(Exception ex, UpdateStep step) { Mark(ex, step); return false; }

    /// <summary>Runs a step: an error passes by as it is (its type, its stack), with the step written on it.</summary>
    public static async Task<T> At<T>(UpdateStep step, Func<Task<T>> run)
    {
        try { return await run(); }
        catch (Exception ex) when (Note(ex, step)) { throw; }
    }

    /// <inheritdoc cref="At{T}(UpdateStep, Func{Task{T}})"/>
    public static void At(UpdateStep step, Action run)
    {
        try { run(); }
        catch (Exception ex) when (Note(ex, step)) { throw; }
    }

    /// <summary>The step written on the exception, or on one inside it.</summary>
    public static UpdateStep StepOf(Exception ex)
    {
        foreach (var e in Chain(ex)) if (e.Data[StepKey] is UpdateStep s) return s;
        return UpdateStep.Unknown;
    }

    public static UpdateFailKind Of(Exception ex) => Of(ex, StepOf(ex));

    public static UpdateFailKind Of(Exception ex, UpdateStep step)
    {
        if (ex is Updater.RollbackFailedException) return UpdateFailKind.RollbackFailed;   // before the refusal it has inside: "nothing changed" would be false
        if (Updater.BlockedByWindows(ex)) return UpdateFailKind.WindowsRefused;
        var all = Chain(ex).ToList();
        // Only while the app talks to GitHub: something cancelled later isn't GitHub's
        if (step is UpdateStep.Search or UpdateStep.Download)
        {
            if (all.Any(e => e is HttpRequestException { StatusCode: not null } or JsonException)) return UpdateFailKind.GithubAnswer;
            if (all.Any(e => e is HttpRequestException or OperationCanceledException)) return UpdateFailKind.Unreachable;
            if (all.Any(e => e is HttpIOException or SocketException or TimeoutException)) return step == UpdateStep.Search ? UpdateFailKind.Unreachable : UpdateFailKind.DownloadStopped;
        }
        // The Check step throws this only for a signature or SHA-256 that is missing or doesn't match
        if (step == UpdateStep.Check && ex is InvalidDataException) return UpdateFailKind.NotVerified;
        return WindowsCode(ex) switch
        {
            39 or 112 => UpdateFailKind.DiskFull,          // ERROR_HANDLE_DISK_FULL, ERROR_DISK_FULL
            5 or 32 or 33 => UpdateFailKind.FileBlocked,   // ERROR_ACCESS_DENIED, ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
            _ => UpdateFailKind.Other,
        };
    }

    /// <summary>The Windows error code of the error or of one inside it (0: none): a Win32Exception's, or the one inside a file error's HRESULT.</summary>
    public static int WindowsCode(Exception ex)
    {
        foreach (var e in Chain(ex))
        {
            if (e is Win32Exception w) return w.NativeErrorCode;
            if (e is IOException or UnauthorizedAccessException && (uint)e.HResult >> 16 == 0x8007) return e.HResult & 0xFFFF;
        }
        return 0;
    }

    /// <summary>
    /// What the Log says: the step, the exceptions' types, the HTTP status, the Windows error code and the message. The message of the
    /// error inside comes only for a rollback (as before) and for the network, where it says what failed and has no path in it. A version
    /// Windows blocked says Smart App Control when it was that.
    /// </summary>
    public static string LogLine(Exception ex, string version, string current = null)
    {
        var step = StepOf(ex);
        var kind = Of(ex, step);
        var facts = Chain(ex).Select(e => e.GetType().Name).Distinct().ToList();
        if (Chain(ex).OfType<HttpRequestException>().Select(e => e.StatusCode).FirstOrDefault(s => s != null) is { } status) facts.Add("HTTP " + (int)status);
        if (WindowsCode(ex) is var code && code != 0) facts.Add("Windows error " + code);
        var says = string.IsNullOrWhiteSpace(ex.Message) ? ErrorWords.Of(ex) : Loc.En(ex.Message);
        var inside = ErrorWords.Of(ex);
        if (kind is UpdateFailKind.RollbackFailed or UpdateFailKind.Unreachable or UpdateFailKind.DownloadStopped && !says.Contains(inside)) says += " (" + inside + ")";
        var what = step switch
        {
            UpdateStep.Search => "asking GitHub for the latest version",
            UpdateStep.Download => "the download",
            UpdateStep.Check => "the signature and SHA-256 check",
            UpdateStep.Swap => "putting the new version in place",
            UpdateStep.Start => "starting the new version",
            _ => "the update",
        };
        // Smart App Control is named only here: the toast says Windows blocked it (a group policy, 1260, isn't Smart App Control)
        if (kind == UpdateFailKind.WindowsRefused && UpdateRetry.MayChangeItsMind(ex)) says = says.TrimEnd().TrimEnd('.') + ". Windows (Smart App Control) blocked it.";
        return $"Update{(version == null ? "" : " to " + Updater.Clean(version))}: {what} failed [{string.Join(", ", facts)}]: {says}" + (current == null ? "" : $" The app stays on {Updater.Clean(current)}.");
    }

    static IEnumerable<Exception> Chain(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException) yield return e;
    }
}
