using System.Net;
using System.Net.Http;
using System.Text;

namespace SRT.Core;

/// <summary>What Settings > About > Check this file found.</summary>
public enum FileCheckResult
{
    /// <summary>The file's SHA-256 is the one in the release's .sha256, and that .sha256 is signed with the project's key.</summary>
    Official,
    /// <summary>The release is signed, but its hash isn't this file's: not the file the project released.</summary>
    Different,
    /// <summary>The release's .sha256 isn't signed with the project's key (or can't be read): nothing to compare with.</summary>
    NotSigned,
    /// <summary>GitHub has no release for this version (a build made on a PC, or a test build not released).</summary>
    NoRelease,
    /// <summary>GitHub didn't answer.</summary>
    NoNetwork,
}

/// <summary>
/// Settings > About > Check this file: the SHA-256 of the running exe against Pickroute.exe.sha256 of the release with the same
/// version, and that .sha256 signed with the project's key (the same check an update gets before it installs). It says where
/// the file comes from, not that a program is free of risk. Only github.com is asked, and only when the button is pressed.
/// </summary>
public static class FileCheck
{
    /// <summary>The release's .sha256 for this version: https://github.com/{repo}/releases/download/v{version}/Pickroute.exe.sha256.</summary>
    public static string ShaUrl(string version) => $"https://github.com/{Updater.Repo}/releases/download/v{Updater.Clean(version)}/{Updater.ReleaseExe}.sha256";

    /// <summary>The release's page, for the result's link.</summary>
    public static string ReleaseUrl(string version) => $"https://github.com/{Updater.Repo}/releases/tag/v{Updater.Clean(version)}";

    /// <summary>The verdict from what was downloaded: the signature first (without it the hash proves nothing), then the hash.</summary>
    public static FileCheckResult Verdict(string fileSha, string version, byte[] shaFile, string sig, string publicKey = Updater.PublicKey)
    {
        if (!Updater.SignedByProject(version, shaFile, sig, publicKey)) return FileCheckResult.NotSigned;
        var want = Updater.ParseSha256(Encoding.UTF8.GetString(shaFile), Updater.ReleaseExe);
        if (want == null) return FileCheckResult.NotSigned;
        return string.Equals(want, fileSha, StringComparison.OrdinalIgnoreCase) ? FileCheckResult.Official : FileCheckResult.Different;
    }

    /// <summary>The line the About row (and the first start's page) shows for a result: short; the SHA-256 is in its tip.</summary>
    public static string Text(FileCheckResult r, string version) => r switch
    {
        FileCheckResult.Official => Loc.F("File verified: it matches the signed Pickroute {0} release. That proves where it comes from, not that any program is risk-free.", Updater.Clean(version)),
        FileCheckResult.Different => Loc.F("Not the released Pickroute {0}: this file's fingerprint is different. Download it again from the GitHub release.", Updater.Clean(version)),
        FileCheckResult.NotSigned => Loc.T("Couldn't check: the release's hash isn't signed with the project's key."),
        FileCheckResult.NoRelease => Loc.F("There is no release of Pickroute {0} on GitHub to check against. A copy built on a PC has none.", Updater.Clean(version)),
        _ => Loc.T("Couldn't reach GitHub. Check your connection and try again."),
    };

    /// <summary>
    /// Downloads the .sha256 and its .sig (4 KB at most each, as an update does) and gives the verdict for <paramref name="fileSha"/>.
    /// A 404 is "no release"; any other failure to download is "no network".
    /// </summary>
    public static async Task<FileCheckResult> Run(string fileSha, string version, HttpMessageHandler handler = null, CancellationToken ct = default)
    {
        using var http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = TimeSpan.FromSeconds(20);
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppIds.UserAgent);
        var url = ShaUrl(version);
        byte[] shaFile, sig;
        try
        {
            shaFile = await Updater.GetSmall(http, url, ct);
            sig = await Updater.GetSmall(http, url + ".sig", ct);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound) { return FileCheckResult.NoRelease; }
        catch (InvalidDataException) { return FileCheckResult.NotSigned; }
        catch (Exception) when (!ct.IsCancellationRequested) { return FileCheckResult.NoNetwork; }
        return Verdict(fileSha, version, shaFile, Encoding.UTF8.GetString(sig));
    }
}
