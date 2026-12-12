using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using SRT;
using SRT.Core;

// O que não deve ligar uma pessoa ao que faz (1.2.0): os botões das ideias fora das estatísticas com a ID, a pasta SRT_Dados só para
// admins, SYSTEM e a própria conta, o Discord sem mapa, servidor nem hora com Hide usernames, e as frases dos documentos que o código
// desmentia. As horas ao milissegundo e a ordem das linhas no servidor testam-se no Worker (worker/stats/test).
static class SemLigacoesTests
{
    static readonly BindingFlags Priv = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static string Repo => SecurityTests.Repo();
    static string Read(params string[] rel) => File.ReadAllText(Path.Combine([Repo, .. rel])).Replace("\r\n", "\n");

    public static void Run(Action<string, bool, string> check)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "srt-ligacoes-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            Ideias(check, tmp);
            Pasta(check, tmp);
            Discord(check);
            Documentos(check);
        }
        finally
        {
            Telemetry.SetOff(true);
            Telemetry.TestSend = null;
            Telemetry.Start(false, () => (null, null, new()), false, Path.Combine(tmp, "reset.json"));
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    /// <summary>V4: Send idea, Vote e Delete my votes não vão no relatório com a ID; abrir o painel vai.</summary>
    static void Ideias(Action<string, bool, string> check, string tmp)
    {
        var contract = TelemetryTests.Contract().GetProperty("notCounted").GetProperty("clicks").EnumerateArray().Select(x => x.GetString()).ToList();
        // 1.2.0: mais o Review e o Send do formulário Report a problem
        check("V4: os botões das ideias (e do formulário) que a app não conta são os do contrato (o Worker deita-os fora nas versões antigas)",
            Telemetry.NotCounted.OrderBy(x => x).SequenceEqual(contract.OrderBy(x => x)) && contract.Count == 8, string.Join(", ", contract));

        var sent = new List<string>();
        Telemetry.TestSend = (url, body) => { if (url.EndsWith("/v1", StringComparison.Ordinal)) lock (sent) sent.Add(body); return Task.FromResult(true); };
        Telemetry.Start(false, () => ("cs2open", "usb", new()), true, Path.Combine(tmp, "v4-telemetry.json"), off: false);
        foreach (var n in new[] { "Ideas_Click", "IdeaSend_Click", "IdeaVote_Click", "IdeaVote_Click", "IdeasForget_Click", "ChangeIp_Click" }) Telemetry.Click(n);
        var send = typeof(Telemetry).GetMethod("Send", Priv) ?? throw new Exception("sem Send");
        if (send.Invoke(null, null) is Task t) t.Wait(TimeSpan.FromSeconds(10));
        string body; lock (sent) body = string.Join("\n", sent);
        check("V4: o relatório leva Ideas_Click e ChangeIp_Click, nunca IdeaSend_Click, IdeaVote_Click nem IdeasForget_Click",
            body.Contains("\"Ideas_Click\"") && body.Contains("\"ChangeIp_Click\"") && !body.Contains("IdeaSend_Click") && !body.Contains("IdeaVote_Click") && !body.Contains("IdeasForget_Click"), body);
        Telemetry.SetOff(true);
        Telemetry.TestSend = null;
    }

    /// <summary>V8: SRT_Dados só para Administrators e SYSTEM (controlo total) e a própria conta (só leitura), nada herdado de Program Files.</summary>
    static void Pasta(Action<string, bool, string> check, string tmp)
    {
        var me = DataLock.Me;
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var packages = new SecurityIdentifier("S-1-15-2-1");
        var auth = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var acl = DataLock.Acl(me);
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        var whoReads = rules.Where(r => r.AccessControlType == AccessControlType.Allow).Select(r => (SecurityIdentifier)r.IdentityReference).ToList();
        check("V8: a pasta de dados não herda nada, é dos Administrators, e nem Users, nem Authenticated Users, nem as apps da Store leem",
            acl.AreAccessRulesProtected && admins.Equals(acl.GetOwner(typeof(SecurityIdentifier))) && !whoReads.Contains(users) && !whoReads.Contains(packages) && !whoReads.Contains(auth),
            string.Join(", ", whoReads));
        var mine = rules.FirstOrDefault(r => me.Equals(r.IdentityReference));
        check("V8: a própria conta lê (Settings > Open data folder abre) e não escreve; Administrators e SYSTEM em controlo total",
            mine != null && mine.FileSystemRights.HasFlag(FileSystemRights.ReadAndExecute) && (mine.FileSystemRights & (FileSystemRights.WriteData | FileSystemRights.Delete | FileSystemRights.ChangePermissions)) == 0
            && rules.Count(r => r.FileSystemRights == FileSystemRights.FullControl) == 2 && DataLock.Locked(acl, me), "");

        // As permissões de C:\Program Files herdadas: Users e ALL APPLICATION PACKAGES leem. Isso não está trancado.
        var inherited = new DirectorySecurity();
        inherited.SetOwner(admins);
        inherited.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, AccessControlType.Allow));
        inherited.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
        var meWrites = DataLock.Acl(me);
        meWrites.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.Modify, AccessControlType.Allow));
        check("V8: a pasta como a Install a deixava (Users a ler) e uma em que a própria conta escreve não contam como trancadas",
            !DataLock.Locked(inherited, me) && !DataLock.Locked(meWrites, me), "");

        // Sem admin nada muda; numa pasta que qualquer programa muda (a temporária) também não: um link lá dentro levaria a mudança a outro sítio
        var data = Path.Combine(tmp, "SRT_Dados");
        Directory.CreateDirectory(data);
        var before = new DirectoryInfo(data).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        var notAdmin = DataLock.Lock(data, tmp, false, me);
        var userFolder = DataLock.Lock(data, tmp, true, me);
        var after = new DirectoryInfo(data).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        check("V8: sem admin, ou com a app numa pasta que programas sem admin mudam, a pasta fica como está",
            notAdmin == "not as admin" && userFolder == "the app's folder can be changed without admin rights" && before == after, $"{notAdmin} | {userFolder}");

        var hasLink = typeof(DataLock).GetMethod("HasLink", Priv) ?? throw new Exception("sem HasLink");
        var inner = Path.Combine(data, "avatars");
        Directory.CreateDirectory(inner);
        var plain = (bool)hasLink.Invoke(null, [data])!;
        var target = Path.Combine(tmp, "elsewhere");
        Directory.CreateDirectory(target);
        var junction = Path.Combine(inner, "j");
        var made = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c mklink /J \"{junction}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true });
        made?.WaitForExit(10_000);
        var linked = Directory.Exists(junction) && (bool)hasLink.Invoke(null, [data])!;
        check("V8: uma junction dentro da pasta (mesmo numa subpasta) é vista antes de mexer nas permissões", !plain && linked, $"plain={plain} linked={linked}");
        try { Directory.Delete(junction); } catch { }

        var app = Read("src", "App.xaml.cs");
        check("V8: a cada arranque, como admin e fora da janela, a pasta de dados é trancada (ao lado do S1 das sessões)",
            app.Contains("DataLock.AtStart();") && app.IndexOf("DataLock.AtStart();", StringComparison.Ordinal) > app.IndexOf("SessionStore.SecureAtStart();", StringComparison.Ordinal), "");
    }

    /// <summary>V9: Hide usernames (o modo streamer, a build de gravação) esconde no Discord o servidor, o mapa, a hora e "Community server".</summary>
    static void Discord(Action<string, bool, string> check)
    {
        var now = new DateTime(2026, 12, 4, 21, 5, 0, DateTimeKind.Utc);
        var look = new DiscordLook { Details = "{server} · {map} · {time}", State = "{mode} · {protected}", ShareMap = true, ShareServer = true, ShowTime = true };
        var open = new PresenceState(true, now.AddMinutes(-65), true, PlayWhere.Community, "de_dust2", "Retakes EU");
        var shown = DiscordText.Activity(open, look, now)!.ToJsonString();
        var hidden = DiscordText.Activity(open with { Hidden = true }, look, now)!.ToJsonString();
        check("V9: sem Hide usernames o Discord mostra o que a página pede (servidor, mapa, hora)",
            shown.Contains("Retakes EU") && shown.Contains("Dust2") && shown.Contains("timestamps") && shown.Contains("Community server"), shown);
        check("V9: com Hide usernames nem o servidor, nem o mapa, nem a hora, nem \"Community server\" chegam ao Discord",
            !hidden.Contains("Retakes") && !hidden.Contains("Dust2") && !hidden.Contains("timestamps") && !hidden.Contains("1 h") && !hidden.Contains("Community"), hidden);
        var mm = DiscordText.Activity(open with { Hidden = true, Where = PlayWhere.Matchmaking, Map = null, Server = null }, look, now)!.ToJsonString();
        check("V9: com Hide usernames o matchmaking continua a dizer-se (não leva a lado nenhum)", mm.Contains("Matchmaking") && !mm.Contains("timestamps"), mm);
        var scoreHidden = DiscordText.Fill("{score}", open with { Hidden = true, Score = "CT 8 : 5 T" }, new DiscordLook { ShareScore = true }, now) ?? "";
        check("V9: com Hide usernames o resultado também não chega ao Discord, mesmo com Share the score ligado", !scoreHidden.Contains("8"), scoreHidden);
        var extras = Read("src", "Views", "MainWindow.Extras.cs");
        check("V9: o que vai para o Discord leva o Hide usernames da janela (o modo streamer e a gravação contam)",
            extras.Contains("return new PresenceState(true, _cs2Since, _protOn, where, _cs2Map ?? gsiMap ?? srv?.Map, name, HideLogins, Cs2GameState.ScoreForDiscord(GameScore, HideLogins),"), "");
        var privacy = Read("docs", "PRIVACY-AND-SECURITY.md");
        check("V9: a PRIVACY tem uma linha para o Discord: quem vê e o que o Hide usernames tira",
            privacy.Contains("| Discord, the app on your PC") && privacy.Contains("also people in Discord servers you share") && privacy.Contains("With Hide usernames on"), "");
    }

    /// <summary>V11: as frases que o código desmentia saíram; as novas dizem o que o código faz.</summary>
    static void Documentos(Action<string, bool, string> check)
    {
        var files = new[] { Read("README.md"), Read("docs", "PRIVACY-AND-SECURITY.md"), Read("docs", "TELEMETRY.md"), Read("worker", "stats", "src", "ideas.js"), Read("tools", "site-pages.mjs") };
        var gone = new[] { "can't be joined", "can't be tied", "no server of ours that sees", "never to a person", "nothing links it to the report above", "isn't tied to your name", "nothing here can be joined" };
        var left = gone.Where(g => files.Any(f => f.Contains(g, StringComparison.OrdinalIgnoreCase))).ToList();
        check("V11: nenhum documento diz que as estatísticas não se podem juntar a nada, nem que nenhum servidor nosso vê o IP", left.Count == 0, string.Join(" | ", left));
        var site = Read("tools", "site-pages.mjs");
        check("V11: o is-it-safe já não diz \"never a list\" ao lado das regiões desligadas", !site.Contains("never a text, a path or a list") && site.Contains("never a free text or a path"), "");
        var privacy = Read("docs", "PRIVACY-AND-SECURITY.md");
        check("V11: a PRIVACY diz que a Cloudflare vê o IP, que as cópias anteriores guardam o que se apaga e que a pasta é só para admins e a própria conta",
            privacy.Contains("no server of ours keeps your IPs") && privacy.Contains("copies made before keep it until they go") && privacy.Contains("only admins, SYSTEM and your own Windows account can read it"), "");
        var readme = Read("README.md");
        check("V11: o README diz que cada relatório fica com a hora e não o momento, e que as ideias não se ligam pelos botões",
            readme.Contains("keeps each report with its hour, never the exact time") && readme.Contains("don't count the Send idea, Vote and Delete my votes buttons"), "");
        check("V1: o README, o TELEMETRY e o RELEASING dizem que o sinal de 5 minutos fica sob uma chave com segredo, não sob a ID",
            readme.Contains("filed under a key made from the ID with a secret only the server has") && Read("docs", "TELEMETRY.md").Contains("The server keeps only the last one, not under the ID")
            && Read("docs", "RELEASING.md").Contains("npx wrangler@4.101.0 secret put LIVE_SALT"), "");
    }
}
