using System.Text;

namespace SRT.Core;

/// <summary>
/// CS2's launch options in Steam (localconfig.vdf of each account, apps > 730 > LaunchOptions). The app adds -condebug -conclearlog
/// there so CS2 writes console.log even when Steam opens it (without it, kicks and bans were only seen when the app opened CS2).
/// <list type="bullet">
/// <item>Only with Steam closed: Steam keeps the file in memory and writes it back when it exits, so a change made while it runs is lost.</item>
/// <item>Nothing already there is removed or reordered: the two options are added at the end, each only if it is missing.</item>
/// <item>A file the parser can't write back token for token is left as it is (<see cref="VdfNode.RoundTrips"/>).</item>
/// <item>A backup of each file goes to SRT_Dados\launch-options before it is written.</item>
/// </list>
/// </summary>
public static class Cs2LaunchOptions
{
    public static IReadOnlyList<string> Needed => Cs2Launch.ConsoleFlags;

    static string[] Words(string options) => (options ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Both options are there (as their own words, any case).</summary>
    public static bool Has(string options)
    {
        var w = Words(options);
        return Needed.All(n => w.Any(x => x.Equals(n, StringComparison.OrdinalIgnoreCase)));
    }

    static List<string> Missing(string options)
    {
        var w = Words(options);
        return Needed.Where(n => !w.Any(x => x.Equals(n, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>The options with the missing ones added at the end; what was there stays exactly as it was.</summary>
    public static string Add(string options)
    {
        var missing = Missing(options);
        if (missing.Count == 0) return options;
        var kept = (options ?? "").TrimEnd();
        return (kept.Length == 0 ? "" : kept + " ") + string.Join(" ", missing);
    }

    /// <summary>Already: both options were there, nothing to write (not a failure). Why: the words for the Log when not Changed.</summary>
    public sealed record Patched(string Text, string Before, string After, bool Changed, string Why, bool Already = false);

    const string CantKeep = "the file has something the app can't keep exactly, so it was left as it is";

    /// <summary>
    /// localconfig.vdf with 730's LaunchOptions completed. Changed false with a reason when nothing should be written (already there,
    /// or a file the app can't keep exactly). A missing apps or 730 section is made, as Steam does when you type launch options.
    /// Only that one line changes: every other byte of the file stays as it was. Rewriting the whole file left out any account whose
    /// file the parser couldn't write back exactly (an escape such as \n in a friend's text, say), and that account then opened CS2
    /// without its console log. Still left as it is: words without quotes, a section that doesn't close, or two
    /// sections with the same name on the way to 730 (which one Steam reads is a guess).
    /// </summary>
    public static Patched Patch(string vdf)
    {
        if (string.IsNullOrWhiteSpace(vdf)) return new(null, null, null, false, "the file is empty");
        var root = Spans.Read(vdf);
        if (root == null) return new(null, null, null, false, CantKeep);
        var steam = root.At(SteamSection, out var twice);
        if (twice) return new(null, null, null, false, CantKeep);
        if (steam == null) return new(null, null, null, false, "it isn't a Steam localconfig.vdf");
        var nl = vdf.Contains("\r\n") ? "\r\n" : "\n";
        string Q(string s) => "\"" + s + "\"";
        string Section(string key, string body, string ind) => ind + Q(key) + nl + ind + "{" + nl + body + ind + "}" + nl;
        var line = Q(Key) + "\t\t" + Q(string.Join(" ", Needed));
        var apps = steam.Child(Apps, out twice);
        if (twice) return new(null, null, null, false, CantKeep);
        string text, before = null;
        if (apps == null)
        {
            var ind = steam.Indent(vdf) + "\t";
            text = steam.InsertBeforeClose(vdf, Section(Apps, Section(AppId, ind + "\t\t" + line + nl, ind + "\t"), ind));
        }
        else if (apps.Child(AppId, out twice) is not Spans.Node cs2)
        {
            if (twice) return new(null, null, null, false, CantKeep);
            var ind = apps.Indent(vdf) + "\t";
            text = apps.InsertBeforeClose(vdf, Section(AppId, ind + "\t" + line + nl, ind));
        }
        else
        {
            var value = cs2.Value(Key, out twice);
            if (twice || cs2.Child(Key, out _) != null) return new(null, null, null, false, CantKeep);
            if (value == null) text = cs2.InsertBeforeClose(vdf, cs2.Indent(vdf) + "\t" + line + nl);
            else
            {
                before = value.Text;
                var missing = Missing(before);
                if (missing.Count == 0) return new(null, before, before, false, "already there", Already: true);
                // The raw text keeps its own escapes: the options go after it, and they have none of their own
                var raw = vdf[(value.Start + 1)..(value.End - 1)].TrimEnd(' ', '\t');
                text = vdf[..value.Start] + Q((raw.Length == 0 ? "" : raw + " ") + string.Join(" ", missing)) + vdf[value.End..];
            }
        }
        // Read back the way Steam will: the options are there, and nothing else moved
        var check = Spans.Read(text)?.At(SteamSection, out _)?.Child(Apps, out _)?.Child(AppId, out _)?.Value(Key, out _);
        if (check == null || !Has(check.Text)) return new(null, null, null, false, CantKeep);
        return new(text, before, Add(before), true, null);
    }

    /// <summary>
    /// Steam's localconfig.vdf read with where each piece is, so one line can change and the rest stays byte for byte.
    /// The same reading as <see cref="KeyValues.Steam"/> (a backslash takes the next character, // comments skipped), but stricter:
    /// anything that reader would have to guess at (a word without quotes, a key with no value, a section left open, nesting past 32)
    /// gives null, and the file is not written. A quoted "{" or "}" is text in both, as in Steam.
    /// </summary>
    internal static class Spans
    {
        public sealed record Token(string Text, bool Quoted, int Start, int End);

        public sealed class Node
        {
            /// <summary>The "{" and "}" of this section (-1 for the file itself).</summary>
            public Token Open, Close;
            public readonly List<(Token Key, Token Value, Node Child)> Items = new();

            IEnumerable<(Token Key, Token Value, Node Child)> Named(string key) => Items.Where(i => i.Key.Text.Equals(key, StringComparison.OrdinalIgnoreCase));

            /// <summary>The section named key (any case, as Steam), or null. Twice: there is more than one item by that name.</summary>
            public Node Child(string key, out bool twice)
            {
                var all = Named(key).ToList();
                twice = all.Count > 1;
                return all.Count == 1 ? all[0].Child : null;
            }

            /// <summary>The text value named key, or null.</summary>
            public Token Value(string key, out bool twice)
            {
                var all = Named(key).ToList();
                twice = all.Count > 1;
                return all.Count == 1 ? all[0].Value : null;
            }

            public Node At(IEnumerable<string> keys, out bool twice)
            {
                var n = this;
                twice = false;
                foreach (var k in keys) if ((n = n.Child(k, out twice)) == null || twice) return null;
                return n;
            }

            /// <summary>The tabs or spaces before this section's "}" when it starts its own line (as Steam writes it).</summary>
            public string Indent(string text)
            {
                var lineStart = text.LastIndexOf('\n', Close.Start - 1) + 1;
                var lead = text[lineStart..Close.Start];
                return lead.All(c => c is ' ' or '\t') ? lead : "";
            }

            /// <summary>The text with <paramref name="lines"/> put on their own lines just before this section's "}".</summary>
            public string InsertBeforeClose(string text, string lines)
            {
                var lineStart = text.LastIndexOf('\n', Close.Start - 1) + 1;
                if (text[lineStart..Close.Start].All(c => c is ' ' or '\t')) return text[..lineStart] + lines + text[lineStart..];
                var nl = lines.EndsWith("\r\n", StringComparison.Ordinal) ?"\r\n" : "\n";
                return text[..Close.Start] + nl + lines + text[Close.Start..];
            }
        }

        public static Node Read(string text)
        {
            var tokens = Tokens(text);
            if (tokens == null) return null;
            var i = 0;
            var root = Body(tokens, ref i, 0, null);
            return root != null && i == tokens.Count ? root : null;
        }

        static Node Body(List<Token> k, ref int i, int depth, Token open)
        {
            if (depth > 32) return null;
            var node = new Node { Open = open };
            while (i < k.Count)
            {
                var key = k[i++];
                if (!key.Quoted && key.Text == "}") { if (open == null) return null; node.Close = key; return node; }
                if (!key.Quoted || i >= k.Count) return null;   // a "{" with no name, or a name at the very end
                var v = k[i++];
                if (!v.Quoted && v.Text == "{")
                {
                    var child = Body(k, ref i, depth + 1, v);
                    if (child == null) return null;
                    node.Items.Add((key, null, child));
                }
                else if (v.Quoted) node.Items.Add((key, v, null));
                else return null;   // a name straight before "}"
            }
            return open == null ? node : null;   // a section never closed
        }

        static List<Token> Tokens(string t)
        {
            var list = new List<Token>();
            var p = 0;
            while (p < t.Length)
            {
                var ch = t[p];
                if (char.IsWhiteSpace(ch)) { p++; continue; }
                if (ch == '/' && p + 1 < t.Length && t[p + 1] == '/') { while (p < t.Length && t[p] != '\n') p++; continue; }
                if (ch is '{' or '}') { list.Add(new(ch.ToString(), false, p, p + 1)); p++; continue; }
                if (ch != '"') return null;   // a word without quotes (#include, [$WIN32]): its meaning is a guess
                var start = p++;
                var sb = new StringBuilder();
                while (p < t.Length && t[p] != '"')
                {
                    if (t[p] == '\\' && p + 1 < t.Length) { sb.Append(t[p + 1]); p += 2; continue; }
                    sb.Append(t[p++]);
                }
                if (p >= t.Length) return null;   // a quote never closed
                // a quoted "{" or "}" is text, as Steam and the app's own reader take it (a friend's name "{" left the file unwritten)
                list.Add(new(sb.ToString(), true, start, ++p));
            }
            return list;
        }
    }

    // Where the launch options are in localconfig.vdf: UserLocalConfigStore > Software > Valve > Steam > apps > 730 > LaunchOptions.
    static readonly string[] SteamSection = { "UserLocalConfigStore", "Software", "Valve", "Steam" };
    const string Apps = "apps", AppId = "730", Key = "LaunchOptions";

    /// <summary>
    /// The options with the console flags the app added taken out: each of <see cref="Needed"/> that <paramref name="original"/> (the
    /// options before the app's first write) didn't have. Everything else stays as it was, spaces included.
    /// </summary>
    public static string Strip(string options, string original)
    {
        if (options == null) return null;
        var had = Words(original);
        var t = options;
        foreach (var n in Needed)
            if (!had.Any(x => x.Equals(n, StringComparison.OrdinalIgnoreCase)))
                t = System.Text.RegularExpressions.Regex.Replace(t, @"(?:^|[ \t]+)" + System.Text.RegularExpressions.Regex.Escape(n) + @"(?=[ \t]|$)", "",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        return t == options ? options : t.TrimStart(' ', '\t');
    }

    /// <summary>
    /// localconfig.vdf with the flags the app added taken out of 730's LaunchOptions (<see cref="Strip"/>), the same one-line way as
    /// <see cref="Patch"/>: every other byte stays. Changed false when there is nothing of the app's there, or a file it can't keep exactly.
    /// </summary>
    public static Patched Unpatch(string vdf, string original)
    {
        if (string.IsNullOrWhiteSpace(vdf)) return new(null, null, null, false, "the file is empty");
        var root = Spans.Read(vdf);
        if (root == null) return new(null, null, null, false, CantKeep);
        var steam = root.At(SteamSection, out var twice);
        if (twice || steam == null) return new(null, null, null, false, CantKeep);
        var apps = steam.Child(Apps, out twice);
        if (twice) return new(null, null, null, false, CantKeep);
        var cs2 = apps?.Child(AppId, out twice);
        if (twice) return new(null, null, null, false, CantKeep);
        var value = cs2?.Value(Key, out twice);
        if (twice) return new(null, null, null, false, CantKeep);
        if (value == null) return new(null, null, null, false, "no launch options", Already: true);
        var raw = vdf[(value.Start + 1)..(value.End - 1)];
        var stripped = Strip(raw, original);
        if (stripped == raw) return new(null, value.Text, value.Text, false, "none of the app's", Already: true);
        var text = vdf[..value.Start] + "\"" + stripped + "\"" + vdf[value.End..];
        // Read back the way Steam will: none of the app's flags left, and the file still reads
        var check = Spans.Read(text)?.At(SteamSection, out _)?.Child(Apps, out _)?.Child(AppId, out _)?.Value(Key, out _);
        if (check == null || Strip(check.Text, original) != check.Text) return new(null, null, null, false, CantKeep);
        return new(text, value.Text, check.Text, true, null);
    }

    /// <summary>
    /// Remove (Settings > Remove everything and quit, Installed apps > Uninstall): every account the app ever wrote (it has a backup in
    /// <paramref name="backupDir"/>, and the oldest one is the file as it was before the app) gets its launch options back without the
    /// flags the app added. Accounts the app never wrote, and flags that were there before it, are left alone. Only with Steam closed:
    /// Steam writes the file back from memory when it exits. A copy of each file goes to the backup folder before it is written.
    /// </summary>
    public static List<AccountResult> RemoveAll(string userData, string backupDir, Func<bool> steamRunning)
    {
        var results = new List<AccountResult>();
        if (userData == null || !Directory.Exists(userData) || backupDir == null || !Directory.Exists(backupDir) || Paths.IsLink(backupDir)) return results;
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var firsts = Directory.GetFiles(backupDir, "*-localconfig-*.vdf")
            .GroupBy(f => Path.GetFileName(f)[..Path.GetFileName(f).IndexOf("-localconfig-", StringComparison.Ordinal)], StringComparer.OrdinalIgnoreCase)
            .Select(g => (Id: g.Key, First: g.OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).First()))
            .ToList();
        foreach (var (id, first) in firsts)
        {
            if (!uint.TryParse(id, out var n) || n == 0) continue;
            var cfgDir = Path.Combine(userData, id, "config");
            if (!File.Exists(Path.Combine(cfgDir, "localconfig.vdf"))) continue;
            try
            {
                // what the account had before the app: no options at all is fine (null), a copy that can't be read leaves the account alone
                var before = File.ReadAllText(Paths.NoLink(first, backupDir), new UTF8Encoding(false));
                var old = Spans.Read(before);
                if (old == null) { results.Add(new(id, false, null, null, CantKeep)); continue; }
                var original = old.At(SteamSection, out _)?.Child(Apps, out _)?.Child(AppId, out _)?.Value(Key, out _)?.Text;
                using var held = SafeFile.Hold(cfgDir);
                string text;
                using (var f = SafeFile.OpenRead(Path.Combine(held.Real, "localconfig.vdf")))
                using (var r = new StreamReader(f, new UTF8Encoding(false)))
                    text = r.ReadToEnd();
                var p = Unpatch(text, original);
                if (!p.Changed) { results.Add(new(id, false, p.Before, p.After, p.Why, p.Already)); continue; }
                if (steamRunning()) { results.Add(new(id, false, p.Before, p.Before, "Steam opened meanwhile")); break; }
                SafeFile.Write(Path.Combine(backupDir, $"{id}-localconfig-{stamp}.vdf"), new UTF8Encoding(false).GetBytes(text));
                SafeFile.Write(held.Real, "localconfig.vdf", new UTF8Encoding(false).GetBytes(p.Text));
                results.Add(new(id, true, p.Before, p.After, null));
            }
            catch (Exception ex) { results.Add(new(id, false, null, null, Cs2ConfigStore.Why(ex))); }
        }
        return results;
    }

    /// <summary>CS2's launch options in a parsed localconfig.vdf, or null when the file has none.</summary>
    public static string Of(VdfNode root) => root.At(SteamSection.Append(Apps).Append(AppId))?.Get(Key);

    public sealed record AccountResult(string Id32, bool Changed, string Before, string After, string Why, bool Already = false)
    {
        /// <summary>Left as it was for a reason (not because both options were already there): one Log line each.</summary>
        public bool Left => !Changed && !Already;
    }

    /// <summary>
    /// Every account folder under <paramref name="userData"/> that has config\localconfig.vdf. Steam must be closed (the caller checks,
    /// and <paramref name="steamRunning"/> is asked again right before each write). Backups go to <paramref name="backupDir"/>.
    /// </summary>
    public static List<AccountResult> ApplyAll(string userData, string backupDir, Func<bool> steamRunning)
    {
        var results = new List<AccountResult>();
        if (userData == null || !Directory.Exists(userData)) return results;
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        foreach (var dir in Directory.GetDirectories(userData))
        {
            var id = Path.GetFileName(dir);
            if (!uint.TryParse(id, out var n) || n == 0) continue;   // "0", "ac" and other folders Steam keeps there aren't accounts
            var cfgDir = Path.Combine(dir, "config");
            var file = Path.Combine(cfgDir, "localconfig.vdf");
            if (!File.Exists(file)) continue;
            try
            {
                // Userdata can be changed by programs without admin rights: the config folder is held (a link is refused), the file is read
                // only if it really is there, and it is written by handle into that same folder (SafeFile).
                using var held = SafeFile.Hold(cfgDir);
                string text;
                using (var f = SafeFile.OpenRead(Path.Combine(held.Real, "localconfig.vdf")))
                using (var r = new StreamReader(f, new UTF8Encoding(false)))
                    text = r.ReadToEnd();
                var p = Patch(text);
                if (!p.Changed) { results.Add(new(id, false, p.Before, p.After, p.Why, p.Already)); continue; }
                if (steamRunning()) { results.Add(new(id, false, p.Before, p.Before, "Steam opened meanwhile")); break; }
                SafeFile.Write(Path.Combine(backupDir, $"{id}-localconfig-{stamp}.vdf"), new UTF8Encoding(false).GetBytes(text));
                SafeFile.Write(held.Real, "localconfig.vdf", new UTF8Encoding(false).GetBytes(p.Text));
                results.Add(new(id, true, p.Before, p.After, null));
            }
            catch (Exception ex) { results.Add(new(id, false, null, null, Cs2ConfigStore.Why(ex))); }
        }
        if (results.Any(r => r.Changed)) PruneBackups(backupDir);
        return results;
    }

    /// <summary>The copies of one account's localconfig.vdf kept in the backup folder: its first one (as it was before the app) and the newest.</summary>
    public const int KeepNewest = 2;

    /// <summary>
    /// Each write keeps a whole copy of the account's localconfig.vdf (it can be a few MB), and the options go in again at each Steam close
    /// the app makes when Steam took them out: with hundreds of accounts the folder only grew. Per account, the oldest copy and the
    /// <see cref="KeepNewest"/> newest stay; the rest go (never through a link).
    /// </summary>
    public static int PruneBackups(string backupDir)
    {
        var removed = 0;
        try
        {
            if (backupDir == null || !Directory.Exists(backupDir) || Paths.IsLink(backupDir)) return 0;
            var byAccount = Directory.GetFiles(backupDir, "*-localconfig-*.vdf")
                .GroupBy(f => Path.GetFileName(f)[..Path.GetFileName(f).IndexOf("-localconfig-", StringComparison.Ordinal)], StringComparer.OrdinalIgnoreCase);
            foreach (var g in byAccount)
            {
                var files = g.OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToList();
                foreach (var f in files.Skip(1).SkipLast(KeepNewest))
                    try { File.Delete(Paths.NoLink(f, backupDir)); removed++; } catch { }
            }
        }
        catch { }
        return removed;
    }

    /// <summary>What the app does for an account that just appeared on this PC while Steam is open.</summary>
    public enum NewAccountStep { Wait, Drop, Restart }

    /// <summary>A new account is looked at for this long, then left to the next time Steam closes.</summary>
    public static readonly TimeSpan NewAccountWatch = TimeSpan.FromMinutes(10);

    /// <summary>Steam is left this long after the account appears, to finish its first login, before it is closed.</summary>
    public static readonly TimeSpan NewAccountSettle = TimeSpan.FromSeconds(10);

    /// <summary>
    /// An account logged in on this PC for the first time while Steam runs: Steam read its localconfig.vdf (none yet, or one without the
    /// options) at that login and writes it back when it exits, so the options only go in with Steam closed. Without this, the new
    /// account opened CS2 without -condebug until Steam happened to close. Restart: close Steam once, add them, open it again on the
    /// same account. Only when that is safe: CS2 isn't open, the account is Steam's account to log in to with Remember me (otherwise
    /// Steam would open on its login screen), and nothing else of the app's is closing Steam (<paramref name="busy"/>: wait).
    /// Drop with a reason for the Log when it is left to the next Steam close; Drop with null when there is nothing to do.
    /// <paramref name="localConfig"/>: the account's localconfig.vdf, null when Steam hasn't written one yet.
    /// </summary>
    public static (NewAccountStep Step, string Why) ForNewAccount(bool on, bool steamRunning, string inUse, string id64, bool cs2Running, bool busy,
        bool remembered, bool autoLogin, string localConfig, TimeSpan sinceSeen)
    {
        if (!on || !steamRunning) return (NewAccountStep.Drop, null);   // Steam closed: the close itself puts them in
        if (localConfig != null && Patch(localConfig) is { Changed: false } p)
            return (NewAccountStep.Drop, p.Already ? null : p.Why.Replace(", so it was left as it is", "", StringComparison.Ordinal));
        if (cs2Running) return (NewAccountStep.Drop, "CS2 was already open");
        if (sinceSeen > NewAccountWatch) return (NewAccountStep.Drop, inUse != id64 ? "Steam wasn't on that account" : "Steam was busy all that time");
        if (inUse != id64 || busy || sinceSeen < NewAccountSettle) return (NewAccountStep.Wait, null);
        if (!remembered || !autoLogin) return (NewAccountStep.Drop, "it wasn't saved with Remember me, so Steam would open on its login screen");
        return (NewAccountStep.Restart, null);
    }

    /// <summary>Accounts whose launch options already have both (read only, Steam may be open). Null when it can't be read.</summary>
    public static (int With, int Total)? Count(string userData) => CountAll(userData) is (int with, int total, _) ? (with, total) : null;

    /// <summary>The same, with how many files couldn't be read (in use, no permission): they are in Total, not in With.</summary>
    /// <remarks>Reads every account's localconfig.vdf: call it off the UI thread.</remarks>
    public static (int With, int Total, int Unreadable)? CountAll(string userData)
    {
        try
        {
            if (userData == null || !Directory.Exists(userData)) return null;
            int with = 0, total = 0, unreadable = 0;
            foreach (var dir in Directory.GetDirectories(userData))
            {
                if (!uint.TryParse(Path.GetFileName(dir), out var n) || n == 0) continue;
                var file = Path.Combine(dir, "config", "localconfig.vdf");
                if (!File.Exists(file)) continue;
                total++;
                try
                {
                    using var f = SafeFile.OpenRead(file);
                    using var r = new StreamReader(f, new UTF8Encoding(false));
                    if (Has(Of(VdfNode.Parse(r.ReadToEnd())))) with++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { unreadable++; }
                catch { }   // read, but not a localconfig.vdf the parser takes: it hasn't got them
            }
            return (with, total, unreadable);
        }
        catch { return null; }
    }
}
