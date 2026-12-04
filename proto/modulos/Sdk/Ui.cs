using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Pickroute.Modules;

/// <summary>
/// The declarative UI. A module never draws: it sends a <see cref="UiPage"/> and Pickroute draws it with its own theme
/// (Theme.xaml), in its own window, and sends back what was clicked. No XAML, HTML or window from the module, so a module can't
/// look like a Steam sign-in or an admin prompt, and every page looks like the rest of the app.
/// </summary>
public sealed record UiPage(string Title, UiNode[] Children);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "t")]
[JsonDerivedType(typeof(UiHeader), "header")]
[JsonDerivedType(typeof(UiGroup), "group")]
[JsonDerivedType(typeof(UiStatus), "status")]
[JsonDerivedType(typeof(UiButtons), "buttons")]
[JsonDerivedType(typeof(UiToggle), "toggle")]
[JsonDerivedType(typeof(UiField), "field")]
[JsonDerivedType(typeof(UiList), "list")]
[JsonDerivedType(typeof(UiTable), "table")]
[JsonDerivedType(typeof(UiEmpty), "empty")]
public abstract record UiNode
{
    /// <summary>Needed by anything that sends events (buttons, toggles, fields, list items); unique on the page.</summary>
    public string? Id { get; init; }
}

public enum Tone { Neutral, Good, Warn, Bad }
public enum ButtonKind { Normal, Primary, Danger }
public enum FieldKind { Text, Number }

/// <summary>The page's title and one sentence under it.</summary>
public sealed record UiHeader(string Title, string? Sub = null) : UiNode;

/// <summary>A card with a title, like the groups in Settings. Groups don't nest.</summary>
public sealed record UiGroup(string? Title, UiNode[] Children) : UiNode;

/// <summary>A state line with the app's colours: neutral, good (green), warn (amber), bad (red).</summary>
public sealed record UiStatus(string Text, Tone Tone = Tone.Neutral, string? Detail = null) : UiNode;

public sealed record UiButton(string Id, string Text, ButtonKind Kind = ButtonKind.Normal, bool Enabled = true);

/// <summary>A row of buttons. Danger buttons ask "Are you sure?" in the app before the event goes to the module.</summary>
public sealed record UiButtons(UiButton[] Items) : UiNode;

/// <summary>A switch, as in Settings: a line and an optional sentence under it.</summary>
public sealed record UiToggle(string Text, bool On, string? Sub = null) : UiNode;

/// <summary>A text or number box. The value goes to the module on Enter or when the box loses focus.</summary>
public sealed record UiField(string Label, string Value, FieldKind Kind = FieldKind.Text, string? Placeholder = null, int MaxLength = 100) : UiNode;

public sealed record UiListItem(string Id, string Title, string? Sub = null, Tone Tone = Tone.Neutral, string? Action = null);

/// <summary>A list of rows; each can have one button (Action). Empty is shown when there are no items.</summary>
public sealed record UiList(UiListItem[] Items, UiEmpty? Empty = null) : UiNode;

/// <summary>A table of text. Empty is shown when there are no rows.</summary>
public sealed record UiTable(string[] Columns, string[][] Rows, UiEmpty? Empty = null) : UiNode;

/// <summary>What a page or a list shows with nothing in it: a line, a sentence and maybe one button.</summary>
public sealed record UiEmpty(string Title, string? Sub = null, UiButton? Button = null) : UiNode;

/// <summary>An event from the drawn page back to the module: click, toggle, change, item.</summary>
public static class UiKinds
{
    public const string Click = "click", Toggle = "toggle", Change = "change", Item = "item";
}

/// <summary>
/// The host checks every page before drawing it; a page that breaks a limit is not drawn (the module's page shows the problem
/// instead). The limits keep a module from freezing the window with a huge tree or flooding it with text.
/// </summary>
public static class UiCheck
{
    public const int MaxNodes = 400, MaxText = 400, MaxRows = 500, MaxColumns = 8, MaxButtons = 6;
    static readonly Regex IdRx = new(@"^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant);

    public static List<string> Problems(UiPage page)
    {
        var p = new List<string>();
        var ids = new HashSet<string>();
        var count = 0;
        Text(page.Title, "title", p);
        Walk(page.Children, 0);
        if (count > MaxNodes) p.Add($"more than {MaxNodes} blocks");
        return p;

        void Id(string? id, bool needed, string what)
        {
            if (id is null) { if (needed) p.Add($"{what}: needs an id"); return; }
            if (!IdRx.IsMatch(id)) p.Add($"{what}: id \"{Cut(id)}\" is not lowercase letters, digits, dots and dashes");
            else if (!ids.Add(id)) p.Add($"{what}: id \"{id}\" is used twice");
        }

        void Walk(UiNode[]? nodes, int depth)
        {
            foreach (var n in nodes ?? [])
            {
                count++;
                switch (n)
                {
                    case null: p.Add("an empty block"); break;
                    case UiHeader h: Id(h.Id, false, "header"); Text(h.Title, "header", p); Text(h.Sub, "header", p); break;
                    case UiGroup g:
                        Id(g.Id, false, "group"); Text(g.Title, "group", p);
                        if (depth > 0) p.Add("groups don't nest");
                        Walk(g.Children, depth + 1);
                        break;
                    case UiStatus s: Id(s.Id, false, "status"); Text(s.Text, "status", p); Text(s.Detail, "status", p); break;
                    case UiButtons b:
                        Id(b.Id, false, "buttons");
                        if (b.Items is null || b.Items.Length is 0 or > MaxButtons) p.Add($"buttons: 1 to {MaxButtons}");
                        foreach (var x in b.Items ?? []) { Id(x.Id, true, "button"); Text(x.Text, "button", p, 40); }
                        break;
                    case UiToggle t: Id(t.Id, true, "toggle"); Text(t.Text, "toggle", p); Text(t.Sub, "toggle", p); break;
                    case UiField f:
                        Id(f.Id, true, "field"); Text(f.Label, "field", p, 60); Text(f.Value, "field", p);
                        if (f.MaxLength is < 1 or > MaxText) p.Add($"field: maxLength 1 to {MaxText}");
                        break;
                    case UiList l:
                        Id(l.Id, true, "list");
                        if (l.Items is null || l.Items.Length > MaxRows) p.Add($"list: at most {MaxRows} items");
                        foreach (var i in l.Items ?? []) { Id(i.Id, true, "list item"); Text(i.Title, "list item", p); Text(i.Sub, "list item", p); Text(i.Action, "list item", p, 40); }
                        if (l.Empty is not null) Walk([l.Empty], depth + 1);
                        break;
                    case UiTable t:
                        Id(t.Id, false, "table");
                        if (t.Columns is null || t.Columns.Length is 0 or > MaxColumns) p.Add($"table: 1 to {MaxColumns} columns");
                        if (t.Rows is null || t.Rows.Length > MaxRows) p.Add($"table: at most {MaxRows} rows");
                        foreach (var r in t.Rows ?? [])
                        {
                            if (r is null || r.Length != (t.Columns?.Length ?? 0)) { p.Add("table: a row doesn't have one cell per column"); break; }
                            foreach (var c in r) Text(c, "table cell", p, 120);
                        }
                        if (t.Empty is not null) Walk([t.Empty], depth + 1);
                        break;
                    case UiEmpty e:
                        Id(e.Id, false, "empty"); Text(e.Title, "empty", p); Text(e.Sub, "empty", p);
                        if (e.Button is not null) { Id(e.Button.Id, true, "button"); Text(e.Button.Text, "button", p, 40); }
                        break;
                    default: p.Add("a block this host doesn't know"); break;
                }
            }
        }
    }

    static void Text(string? s, string what, List<string> p, int max = MaxText)
    {
        if (s is null) return;
        if (s.Length > max) p.Add($"{what}: text longer than {max}");
        if (s.Any(c => char.IsControl(c) && c != '\n')) p.Add($"{what}: control characters");
    }

    static string Cut(string s) => s.Length > 20 ? s[..20] + "..." : s;
}
