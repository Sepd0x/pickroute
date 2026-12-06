using System.Text.Json;
using Pickroute.ModuleHost.Sandbox;
using Pickroute.Modules;

namespace Pickroute.ModuleHost.Engine;

/// <summary>
/// Where installed modules live: %LOCALAPPDATA%\PickrouteProto\modules\&lt;id&gt;\&lt;version&gt; in the prototype (the app would use
/// its own folder). One folder per version, so an update lands next to the old one and going back is switching folders. The
/// store's signature and hash checks come before this step and are not in the prototype.
/// </summary>
static class Store
{
    public static string Root => Environment.GetEnvironmentVariable("PROTO_STORE")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PickrouteProto", "modules");

    public static ModuleManifest Read(string dir)
    {
        var m = JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(dir, "module.json")), ModuleJson.Default.ModuleManifest)
            ?? throw new InvalidDataException("empty module.json");
        var problems = m.Problems();
        if (problems.Count > 0) throw new InvalidDataException("module.json: " + string.Join("; ", problems));
        return m;
    }

    /// <summary>Copies a built module into its version folder and lets only its own AppContainer read it.</summary>
    public static (string Dir, ModuleManifest Manifest) Install(string sourceDir, string flavour = null)
    {
        var m = Read(sourceDir);
        var dir = Path.Combine(Root, m.Id, m.Version + (flavour is null ? "" : "-" + flavour));
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.EnumerateFiles(sourceDir))
        {
            var ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext is ".pdb" or ".txt") continue;
            var to = Path.Combine(dir, Path.GetFileName(f));
            var a = new FileInfo(f); var b = new FileInfo(to);
            if (b.Exists && a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc) continue; // same build, maybe running
            File.Copy(f, to, overwrite: true);
        }
        using (var c = Container.Ensure(m.Id)) c.GrantRead(dir);
        return (dir, m);
    }
}
