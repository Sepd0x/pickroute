#nullable enable
using System.IO;
using SRT.Core;

// O exe da release chama-se Pickroute.exe: o workflow, o .sha256, a assinatura, os links de download e o Installer. Na 1.0.1
// saiu com CS2IPChanger.exe ao lado (o mesmo ficheiro) para as cópias antigas. Um teste por mudança.
static class Rename1Tests
{
    static string Repo(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        var wf = Repo(".github", "workflows", "release.yml");
        // A partir da 1.1.0 a release só leva o Pickroute.exe, e o exe do build já sai com esse nome (AssemblyName no csproj)
        check("Pickroute.exe: o workflow põe o Pickroute.exe do build, sem mudar nomes",
            wf.Contains("Get-FileHash out/Pickroute.exe") && !wf.Contains("CS2IPChanger.exe out/") && !wf.Contains("Copy-Item out/CS2IPChanger.exe"), "");
        check("Pickroute.exe: o .sha256 tem o nome Pickroute.exe (a linha que o release-key e o Updater leem)",
            wf.Contains("WriteAllText(\"$PWD/out/Pickroute.exe.sha256\", \"$hash  Pickroute.exe`n\")"), "");
        check("Pickroute.exe: só o Pickroute.exe é atestado e só ele e o .sha256 vão para o rascunho",
            wf.Contains("subject-path: out/Pickroute.exe\n") && wf.Contains("$files = 'out/Pickroute.exe', 'out/Pickroute.exe.sha256'\n"), "");

        var key = Repo("tools", "release-key.mjs");
        check("Pickroute.exe: o release-key.mjs assina o Pickroute.exe, o primeiro nome do Updater",
            key.Contains("const EXES = ['Pickroute.exe'];") && Updater.AssetNames[0] == "Pickroute.exe" && Updater.ReleaseExe == "Pickroute.exe", "");
        check("Pickroute.exe: verifica cada .sha256 exato, que são o mesmo ficheiro e a atestação de cada um",
            key.Contains("if (shaFile.toString('utf8') !== `${actual}  ${name}\\n`)") && key.Contains("if (new Set(files.map((f) => f.actual)).size !== 1)")
            && key.Contains("for (const { name, exe } of files) {") && !key.Contains("const EXE ="), "");
        check("Pickroute.exe: assina cada .sha256 com a mensagem do Updater e envia os dois .sig numa vez",
            key.Contains("const message = (version, shaFile) => Buffer.concat([Buffer.from(`CS2IPChanger ${version.replace(/^v/i, '')}\\n`, 'utf8'), shaFile]);")
            && key.Contains("const sigPath = path.join(dir, `${name}.sha256.sig`);") && key.Contains("['release', 'upload', tag, ...sigs, '--clobber']"), "");
        var sha = System.Text.Encoding.UTF8.GetBytes(new string('a', 64) + "  Pickroute.exe\n");
        check("Pickroute.exe: a mensagem assinada do Pickroute.exe é \"CS2IPChanger <versão>\\n\" + o .sha256 (igual à do CS2IPChanger.exe)",
            System.Text.Encoding.UTF8.GetString(Updater.SignedMessage("v1.0.1", sha)) == "CS2IPChanger 1.0.1\n" + new string('a', 64) + "  Pickroute.exe\n", "");

        var pages = Repo("tools", "site-pages.mjs");
        // a release sem Pickroute.exe, digest ou .sig é recusada antes (tools/release-gate.mjs, testado em tools/release-gate.test.mjs)
        check("Pickroute.exe: site-pages --release usa o Pickroute.exe da release verificada e guarda-o em release.json",
            pages.Contains("const exe = r.assets.find((a) => a.name === GATE_EXE);") && pages.Contains("const r = await checkRelease(tag);")
            && pages.Contains("const next = { ...was, asset: exe.name,") && Repo("tools", "release-gate.mjs").Contains("export const EXE = 'Pickroute.exe';"), "");
        check("Pickroute.exe: os links de download escritos à mão no README seguem o mesmo exe",
            pages.Contains("const EXE = `${REPO}/releases/download/${rel.tag}/${rel.asset}`;") && pages.Contains("s = s.replaceAll(EXE_LINK, EXE)"), "");
        var readme = Repo("README.md");
        var asset = System.Text.RegularExpressions.Regex.Match(Repo("site", "release.json"), "\"asset\": \"([^\"]+)\"").Groups[1].Value;
        var tag = System.Text.RegularExpressions.Regex.Match(Repo("site", "release.json"), "\"tag\": \"([^\"]+)\"").Groups[1].Value;
        // com a tag de release.json, nunca releases/latest/download: uma release que outro marque Latest não muda o botão
        var links = System.Text.RegularExpressions.Regex.Matches(readme, "releases/download/([^/\"]+)/([^\")<\\s]+)").Select(m => m.Groups[1].Value + "/" + m.Groups[2].Value).ToList();
        // os dois botões passam pela ligação do Worker que conta de onde veio o clique (/get?from=readme&v=<tag>, um 302 para o mesmo exe):
        // contam com a tag que levam, e o Worker junta-lhe o Pickroute.exe
        var viaWorker = System.Text.RegularExpressions.Regex.Matches(readme, "workers\\.dev/get\\?from=[a-z-]+&amp;v=([^\"&]+)\"").Select(m => m.Groups[1].Value + "/" + AppIds.ExeName).ToList();
        links.AddRange(viaWorker);
        check("Pickroute.exe: todos os Download do README apontam para o exe e a tag de release.json",
            links.Count >= 4 && links.All(l => l == tag + "/" + asset) && !readme.Contains("releases/latest/download"), string.Join(",", links) + " / " + tag + "/" + asset);

        check("Pickroute.exe: o Installer copia o exe que corre (Pickroute.exe também) com o nome de sempre",
            Repo("src", "Core", "Installer.cs").Contains("var exe = Path.Combine(target, AppIds.ExeName);") && Repo("src", "Core", "Installer.cs").Contains("var path = Environment.ProcessPath"), "");
        check("Pickroute.exe: uma cópia aberta encontra a outra com qualquer dos dois nomes",
            AppIds.ProcessNames("Pickroute").SequenceEqual(new[] { "Pickroute", "CS2IPChanger" }) && AppIds.ProcessNames("CS2IPChanger").SequenceEqual(new[] { "CS2IPChanger", "Pickroute" })
            && AppIds.ProcessNames("cs2ipchanger").Length == 2 && Count(Repo("src", "App.xaml.cs"), "AppIds.ProcessNames(me.ProcessName)") == 2, "");
    }

    static int Count(string s, string part) { var n = 0; for (var i = s.IndexOf(part); i >= 0; i = s.IndexOf(part, i + part.Length)) n++; return n; }
}
