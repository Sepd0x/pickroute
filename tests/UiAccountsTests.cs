using System.IO;
using System.Text.RegularExpressions;
using SRT;
using SRT.Core;

// Accounts: as etiquetas compridas param a 240 px com "…" e a dica tem-nas inteiras; o menu da conta fica plano,
// mas os 9 Cooldown passam para um submenu "Cooldown" (o menu passava do ecrã a 800 px).
static class UiAccountsTests
{
    static string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { SecurityTests.Repo() }.Concat(p).ToArray())).Replace("\r\n", "\n");

    static string Between(string s, string from, string to)
    {
        var a = s.IndexOf(from, StringComparison.Ordinal);
        if (a < 0) return "";
        var b = s.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        return b < 0 ? s[a..] : s[a..b];
    }

    static List<string> Headers(string s) => Regex.Matches(s, "<MenuItem Header=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();

    public static void Run(Action<string, bool, string> check)
    {
        var xaml = Read("src", "MainWindow.xaml");
        var theme = Read("src", "Theme.xaml");

        // ---------------- A12: etiquetas
        var row = Between(xaml, "<DataTemplate x:Key=\"AccountRow\">", "</DataTemplate>");
        var rowTags = Between(row, "Visibility=\"{Binding HasTags", "</Border>");
        check("Accounts: nas linhas as etiquetas param a 240 px com \"…\" e a dica tem o texto inteiro",
            rowTags.Contains("ToolTip=\"{Binding TagsTip}\"") && rowTags.Contains("Text=\"{Binding Tags}\"")
            && rowTags.Contains("MaxWidth=\"240\"") && rowTags.Contains("TextTrimming=\"CharacterEllipsis\""), rowTags);
        var card = Between(xaml, "<DataTemplate x:Key=\"AccountCard\">", "</DataTemplate>");
        var cardTags = Between(card, "Visibility=\"{Binding HasTags", "</Border>");
        check("Accounts: nos cartões a etiqueta cortada também tem a dica com o texto inteiro",
            cardTags.Contains("ToolTip=\"{Binding TagsTip}\"") && cardTags.Contains("TextTrimming=\"CharacterEllipsis\""), cardTags);
        var longTags = "Extremely Long Name 1 WWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWW";
        check("Accounts: a dica das etiquetas é o texto inteiro e depois onde se mudam; sem etiquetas, nenhuma",
            AccountItem.TagsTipFor(longTags) == longTags + "\nYour tags (right-click > Note and tags)"
            && AccountItem.TagsTipFor("  main ") == "main\nYour tags (right-click > Note and tags)"
            && AccountItem.TagsTipFor(null) == null && AccountItem.TagsTipFor("  ") == null, AccountItem.TagsTipFor(longTags) ?? "null");
        var meta = new AccountItem(new LocalAccount("76561198000000778", "login778", "nome", false, 0), new AccountMeta { Tags = "faceit" });
        check("Accounts: a conta dá a dica das suas etiquetas e a lista de mudanças inclui TagsTip",
            meta.TagsTip == AccountItem.TagsTipFor("faceit") && Read("src", "Models.cs").Contains("nameof(HasTags), nameof(TagsTip)"), meta.TagsTip ?? "null");

        // ---------------- B2: o menu da conta
        var menu = Between(xaml, "<ContextMenu x:Key=\"AccMenu\"", "</ContextMenu>");
        var sub = Between(menu, "<MenuItem Header=\"Cooldown\" Tag=\"&#xE916;\">", "</MenuItem>\n");
        var subHeaders = Headers(sub).Skip(1).ToList();
        var cooldowns = new[] { "Cooldown: 21 hours", "Cooldown: 3 days (72 h)", "Cooldown: 7 days", "Cooldown: 14 days", "Cooldown: 31 days",
            "Cooldown: 45 days", "Cooldown: 181 days", "Custom cooldown…", "Clear cooldown" };
        check("Accounts: o submenu Cooldown tem os 9 itens, pela ordem de antes, e todos marcam o cooldown",
            subHeaders.SequenceEqual(cooldowns) && Regex.Matches(sub, "Click=\"AccCooldown_Click\"").Count == 9
            && new[] { "1260", "4320", "10080", "20160", "44640", "64800", "260640", "-1", "0" }.All(p => sub.Contains($"CommandParameter=\"{p}\"")),
            string.Join(" | ", subHeaders));
        var outside = menu.Replace(sub, "");
        check("Accounts: fora do submenu não fica nenhum Cooldown, e só há um submenu",
            !Headers(outside).Any(h => h.Contains("ooldown")) && Regex.Matches(menu, "AccCooldown_Click").Count == 9
            && Regex.Matches(menu, "<MenuItem Header=\"[^\"]+\" Tag=\"[^\"]+\">").Count == 1, string.Join(" | ", Headers(outside)));
        var flat = new[] { "Log in to this account", "Log in and open CS2", "Copy config to…", "Use as main config", "Open Steam profile", "Open in Leetify",
            "Open in csstats.gg", "Copy SteamID64", "Copy profile link", "Copy profile links of the accounts shown", "Copy CS2 friend code", "Copy username",
            "Change profile…", "Copy look to…", "Copy look from a profile link…", "{Binding DropMenuText}", "{Binding DropRemindMenuText}", "Cooldown",
            "Clear server bans", "{Binding QuickMenuText}", "Favorite (yes/no)", "Note and tags…", "Refresh this one", "{Binding HideMenuText}" };
        var top = Headers(menu).Where(h => !cooldowns.Contains(h)).ToList();
        check("Accounts: o resto do menu fica plano, com os mesmos textos e pela mesma ordem",
            top.SequenceEqual(flat) && Regex.Matches(menu, "<Separator/>").Count == 4, string.Join(" | ", top));
        // Antes 32 itens a seguir; agora os 9 Cooldown abrem ao lado e ficam 24 (cabe a 800 px)
        check("Accounts: o menu tem agora 24 itens no lugar de 32",
            Headers(menu).Count - subHeaders.Count == 24, (Headers(menu).Count - subHeaders.Count).ToString());

        // ---------------- O tema: um item com mais itens abre-os ao lado, na mesma caixa
        var item = Between(theme, "<Style TargetType=\"MenuItem\">", "</Style>");
        check("Tema: um item com submenu mostra a seta à direita e abre os itens ao lado, na caixa dos menus",
            item.Contains("x:Name=\"PART_Popup\"") && item.Contains("IsOpen=\"{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}\"")
            && item.Contains("Placement=\"Right\"") && item.Contains("<ItemsPresenter")
            && item.Contains("<Trigger Property=\"Role\" Value=\"SubmenuHeader\">") && item.Contains("x:Name=\"chev\"") && item.Contains("Text=\"&#xE76C;\"")
            && Between(item, "x:Name=\"PART_Popup\"", "</Popup>").Contains("Background=\"{StaticResource Surface}\" BorderBrush=\"{StaticResource LineStrong}\" BorderThickness=\"1\" CornerRadius=\"10\""), "");
        check("Tema: o submenu não leva outro Zoom (já lhe chega pelo menu)",
            !Between(item, "x:Name=\"PART_Popup\"", "</Popup>").Contains("Zoom"), "");
    }
}
