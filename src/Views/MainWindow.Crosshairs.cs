using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

// Crosshairs: the crosshairs saved by name (Core/Steam/CrosshairLibrary.cs, crosshairs.json next to the Configs store) and put on
// accounts in one go (Cs2ConfigStore.ApplyCrosshair: a backup first, only the crosshair keys, queued while CS2 is open, Undo last sync).
public partial class MainWindow
{
    CrosshairLibrary _xhLib;
    string _xhLibRoot;
    readonly ObservableCollection<XhRow> _xhRows = new();
    /// <summary>The row picked last (its panel opened): it stays lit when the page is filled again.</summary>
    string _xhPicked;
    /// <summary>The crosshair Apply to accounts is open for.</summary>
    XhRow _xhApplying;
    readonly List<XhAccRow> _xhCan = new();
    RowWindow<XhAccRow> _xhCanRows, _xhHasRows, _xhLaunchRows;
    /// <summary>An account's row in Apply to accounts (the XhAccBox style's Height).</summary>
    public const double XhAccRowHeight = 36;
    /// <summary>The control Apply to accounts was opened from (the row's ⋯): the keyboard goes back to it when the panel closes.</summary>
    IInputElement _xhOpener;
    bool _xhCountQueued;

    /// <summary>The library, next to the Configs store (made again when the store is, as in the demo).</summary>
    CrosshairLibrary XhLib => _xhLib != null && _xhLibRoot == Cfg.Root ? _xhLib : _xhLib = new CrosshairLibrary(_xhLibRoot = Cfg.Root);

    bool XhCs2Open() { try { return Cfg.Cs2Running(); } catch { return false; } }

    /// <summary>
    /// Crosshairs turned off by the project: true, and nothing is written. Apply to accounts and Another one say why in a toast; a new
    /// account's pro look (<paramref name="quiet"/>, the app on its own) only in the Log.
    /// </summary>
    bool XhOff(bool quiet = false)
    {
        var sw = ProjectSwitch.Crosshairs; if (ProjectSwitches.Off(sw) is not { } off) return false;
        if (!quiet) return ProjectSays(sw);
        Log.Info($"Config (new account): no pro player's look, {RemoteConfig.NameOf(sw)} is turned off by the project ({RemoteConfig.TextFor(off.Reason, "en")}).");
        return true;
    }

    // ------------------------------------------------------------ Texts (static, so the tests read them without a window)

    /// <summary>The line under the title: "6 saved", "6 accounts", "CS2 closed" (or "None saved yet" and the accounts when empty).</summary>
    public static List<string> XhSummaryParts(int saved, int accounts, bool cs2Open)
    {
        var parts = new List<string> { saved == 0 ? Loc.T("None saved yet") : Loc.F("{0} saved", saved), Fmt.Count(accounts, "account") };
        if (saved > 0) parts.Add(cs2Open ? Loc.T("CS2 open") : Loc.T("CS2 closed"));
        return parts;
    }

    /// <summary>
    /// What a paste holds: the code to save (in the format CS2 imports today), or why not. A whole message works: the code is found in
    /// it. An old CSGO code is turned into a CS2 one (<see cref="CrosshairCode.ToCs2"/>), and <c>Converted</c> says so.
    /// </summary>
    public static (string Code, string Error, bool Converted) XhPasteCheck(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, null, false);
        // A Pickroute share link or code (ShareCode): its crosshair, or why not. A message with a plain CS2 code too reads that code
        if (XhShared(text) is var (shared, why) && (shared != null || CrosshairCode.Find(text) == null))
            return shared != null ? XhPasteCheck(shared.Code) : (null, why, false);
        if (CrosshairCode.Find(text) is string found)
        {
            if (!CrosshairCode.TryDecode(found, out var x)) return (null, Loc.T("This isn't a crosshair code: a match share code looks the same."), false);
            return x.Format == XhFormat.Cs2V1 ? (found, null, false) : (CrosshairCode.Encode(CrosshairCode.ToCs2(x)), null, true);
        }
        var tok = XhToken.Match(text).Value;
        if (tok.StartsWith("CSGO-", StringComparison.Ordinal))
            return (null, tok.Replace("-", "").Length < 29 ? Loc.T("This old CSGO code is cut short: it is CSGO- and five groups of 5 letters.")
                : Loc.T("This isn't a crosshair code. Check it was copied whole."), false);
        if (tok.Length > 0)
            return (null, tok.Length < 46 ? Loc.T("This code is cut short: a CS2 crosshair code is CS and 44 letters.")
                : Loc.T("This isn't a crosshair code. Check it was copied whole."), false);
        return (null, Loc.T("No crosshair code in this text. It starts with CS or CSGO-."), false);
    }

    /// <summary>
    /// The crosshair in a Pickroute share link or code, or why it can't be one (a regions preset, a damaged code); null when the text
    /// has no share code.
    /// </summary>
    public static (SharedCrosshair Crosshair, string Error)? XhShared(string text)
    {
        if (!ShareCode.Has(text)) return null;
        var r = ShareCode.Read(text);
        if (!r.Ok) return (null, r.Error);
        return r.Crosshair != null ? (r.Crosshair, null) : (null, Loc.T("This is a regions preset: import it on Regions, under Preset."));
    }

    static readonly Regex XhToken = new(@"CSGO-[-A-Za-z0-9]*|\bCS[A-Za-z0-9]{6,}", RegexOptions.Compiled);

    /// <summary>A name from the words around the code ("k1ng's crosshair: CSGO-…" is "k1ng's crosshair"), else "Crosshair".</summary>
    public static string XhNameFrom(string text, string code)
    {
        var line = (text ?? "").Split('\n').FirstOrDefault(l => code != null && l.Contains(code)) ?? text ?? "";
        var name = (code == null ? line : line.Replace(code, " ")).Trim(' ', '\t', '\r', ':', '-', '–', '—', '"', '\'', '.', ',');
        name = Regex.Replace(name, @"\s+", " ");
        return name.Length is 0 or > 40 ? Loc.T("Crosshair") : name;
    }

    /// <summary>Where an account stands for a crosshair: it can change, it already has it, or it has no CS2 settings file yet.</summary>
    public enum XhFit { Can, Has, NeedsLaunch }

    /// <summary>
    /// The account's group in Apply to accounts. "Already has it" is what a copy would find (the file with the crosshair put in is the
    /// same settings as now); no user convars file yet needs one CS2 launch first (Cs2ConfigStore skips it).
    /// </summary>
    public static XhFit XhFitOf(CfgSet set, ShareCrosshair x)
    {
        if (set?.Get(CfgPart.Convars) is not string mine) return XhFit.NeedsLaunch;
        return CrosshairCode.Apply(mine, x) is string put && Cs2Config.SameSettings(CfgPart.Convars, put, mine) ? XhFit.Has : XhFit.Can;
    }

    /// <summary>The panel's foot: how many change, the backup and Undo last sync (the first sentence in Text).</summary>
    public static (string Lead, string Tail) XhApplyHint(int n, bool cs2Open) =>
        n == 0 ? (Loc.T("No account ticked."), " " + Loc.T("Tick the accounts that get it."))
        : (n == 1 ? Loc.T("1 account will change.") : Loc.F("{0} accounts will change.", n),
           " " + (cs2Open ? Loc.T("CS2 is open, so they change when it closes. A backup is made first: Configs > Undo last sync takes it back.")
                          : Loc.T("A backup is made first: Configs > Undo last sync takes it back.")));

    public static string XhApplyButton(int n) => n == 0 ? Loc.T("Apply") : Loc.F("Apply to {0}", Fmt.Count(n, "account"));

    /// <summary>
    /// The accounts Apply to accounts opens with ticked, out of those that can change: the ones ticked at the last Apply (that can
    /// change now); else the account Steam is on, or the one used last when Steam is on none; else the only account there is. Never all
    /// by default: a click on Apply must not change accounts nobody picked.
    /// </summary>
    public static HashSet<string> XhDefaultTicks(IEnumerable<string> can, IEnumerable<string> remembered, string inUse, string lastUsed, int accounts)
    {
        var canSet = (can ?? Enumerable.Empty<string>()).ToHashSet();
        var kept = (remembered ?? Enumerable.Empty<string>()).Where(canSet.Contains).ToHashSet();
        if (kept.Count > 0) return kept;
        var first = inUse ?? lastUsed;
        if (first != null) return canSet.Contains(first) ? new HashSet<string> { first } : new HashSet<string>();
        return accounts == 1 && canSet.Count == 1 ? canSet : new HashSet<string>();
    }

    /// <summary>The toast after Apply to accounts.</summary>
    public static string XhAppliedText(string name, int copied, int queued, int failed) =>
        failed > 0 ? Loc.T("Some accounts weren't changed. Details are in the Log.")
        : queued > 0 ? Loc.F("CS2 is open: {0} goes on when it closes.", name)
        : copied > 0 ? Loc.F("{0} is on {1}. Configs > Undo last sync takes it back.", name, Fmt.Count(copied, "account"))
        : Loc.T("Those accounts already have it.");

    /// <summary>A row passes the search: its name, its line or its code.</summary>
    public static bool XhMatches(XhRow r, string q) => string.IsNullOrWhiteSpace(q)
        || new[] { r.Name, r.Summary, r.Code }.Any(s => (s ?? "").Contains(q.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>
    /// The crosshairs in a file: the list Export the list… writes (JSON: name and code), or any text with one code per line (the words
    /// on its line are its name). Only codes that decode.
    /// </summary>
    public static List<(string Name, string Code)> XhParseList(string text)
    {
        var res = new List<(string, string)>();
        var t = (text ?? "").TrimStart((char)0xFEFF).Trim();   // a byte order mark at the start of a file saved by Notepad
        if (t.Length == 0) return res;
        if (t.StartsWith('['))
        {
            try
            {
                using var doc = JsonDocument.Parse(t);
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    string Get(string k) => e.EnumerateObject().FirstOrDefault(p => p.Name.Equals(k, StringComparison.OrdinalIgnoreCase)).Value is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
                    if (CrosshairCode.Find(Get("code")) is string code && CrosshairCode.TryDecode(code, out _)) res.Add((Get("name") ?? Loc.T("Crosshair"), code));
                }
                return res;
            }
            catch (JsonException) { }
        }
        foreach (var line in t.Split('\n'))
            if (CrosshairCode.Find(line) is string code && CrosshairCode.TryDecode(code, out _)) res.Add((XhNameFrom(line, code), code));
        return res;
    }

    /// <summary>
    /// The name a crosshair saved from an account gets: the account's Steam name when it has one, else "Crosshair" (the list makes it
    /// "Crosshair 2"…). Never the login: it would stay in crosshairs.json, on the page with Hide usernames on, and in Export the list….
    /// </summary>
    public static string XhNameForAccount(string steamName) =>
        CfgAccountRow.ShownName(steamName) is var n && !string.IsNullOrWhiteSpace(steamName) && n != Loc.T("this account") ? n : Loc.T("Crosshair");

    /// <summary>The file Export the list… writes: name and code of each, nothing about the accounts.</summary>
    public static string XhListJson(IEnumerable<SavedCrosshair> items) =>
        JsonSerializer.Serialize(items.Select(i => new { name = i.Name, code = i.Code }), new JsonSerializerOptions { WriteIndented = true });

    /// <summary>The code CS2 imports today for a saved one (a code saved by an older version may still be a CSGO one).</summary>
    static string XhCurrent(string code) => CrosshairCode.ToCurrent(code) ?? code;

    // ------------------------------------------------------------ The page

    void ShowCrosshairs()
    {
        _xhLib = null;   // read again: a settings restore or another window may have changed the file
        List<XhRow> rows;
        try { rows = XhLib.Items.Select(XhRowOf).Where(r => r != null).ToList(); }
        catch (Exception ex) { Log.Warn("Crosshairs page: " + Cs2ConfigStore.Why(ex)); return; }
        _xhRows.Clear();
        foreach (var r in rows) { r.Selected = r.Name == _xhPicked; _xhRows.Add(r); }
        ShowXhList();
        var cs2 = XhCs2Open();
        var parts = XhSummaryParts(rows.Count, _accounts.Count, cs2);
        XhSummary.Inlines.Clear();
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0) XhSummary.Inlines.Add(new Run("  ·  ") { Foreground = Ui.Faint });
            XhSummary.Inlines.Add(new Run(parts[i]) { Foreground = cs2 && i == 2 ? Ui.Warn : Ui.Muted });
        }
        var empty = rows.Count == 0;
        // the Pro players tab: its own bar and list; My crosshairs: the page as before (the empty one when none is saved)
        var pro = XhTabs.SelectedIndex == 1;
        XhEmpty.Visibility = empty && !pro ? Visibility.Visible : Visibility.Collapsed;
        foreach (var el in new FrameworkElement[] { XhAddBtn, XhBar, XhHead, XhList }) el.Visibility = empty || pro ? Visibility.Collapsed : Visibility.Visible;
        if (empty || pro) { XhPasteBox.Visibility = Visibility.Collapsed; XhNoMatch.Visibility = Visibility.Collapsed; }
        XhCs2Note.Visibility = cs2 && !empty || cs2 && pro ? Visibility.Visible : Visibility.Collapsed;
        var fav = (_s.XhProFavourites ?? new()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var p in XhProRows()) { p.Selected = false; p.Favourite = fav.Contains(p.Name); }
        XhProGroup.Visibility = pro ? Visibility.Visible : Visibility.Collapsed;
        ShowXhProList();
    }

    /// <summary>The pros the Pro players tab shows: those that match its search, and with Starred only the starred ones.</summary>
    public static List<XhRow> XhProShown(IEnumerable<XhRow> rows, string q, bool starred) =>
        rows.Where(r => (!starred || r.Favourite) && (string.IsNullOrWhiteSpace(q) || r.Name.Contains(q.Trim(), StringComparison.CurrentCultureIgnoreCase))).ToList();

    void ShowXhProList()
    {
        var all = XhProRows();
        var shown = XhProShown(all, XhProSearch.Text, XhProFilter.SelectedIndex == 1);
        XhProList.ItemsSource = shown;
        XhProCount.Text = shown.Count == all.Count ? all.Count.ToString() : $"{shown.Count}/{all.Count}";
    }

    void XhTabs_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (XhProGroup == null) return;
        ShowXhPanel(false, focus: false);
        ShowCrosshairs();
    }

    void XhProSearch_Changed(object sender, TextChangedEventArgs e) { if (XhProList != null) ShowXhProList(); }

    void XhProFilter_Changed(object sender, SelectionChangedEventArgs e) { if (XhProList != null) ShowXhProList(); }

    XhRow XhRowOf(SavedCrosshair s)
    {
        if (!CrosshairCode.TryDecode(s.Code, out var x)) return null;
        var c = CrosshairCode.Preview(x);
        return new XhRow { Name = s.Name, Code = s.Code, Summary = Cs2Config.CrosshairSummary(c), MakeImage = size => CrosshairImage(c, size) };
    }

    /// <summary>The Pro players group: the list that comes with the app (made once; it never changes while the app runs).</summary>
    List<XhRow> _xhProRows;

    List<XhRow> XhProRows() => _xhProRows ??= ProLook.All.Select(p =>
    {
        if (!CrosshairCode.TryDecode(p.Code, out var x)) return null;
        var c = CrosshairCode.Preview(x);
        return new XhRow { Name = p.Nick, Code = p.Code, Pro = p, Viewmodel = ProLook.ViewmodelText(p.Viewmodel) ?? "", Seen = XhSeenText(p), Summary = Cs2Config.CrosshairSummary(c), MakeImage = size => CrosshairImage(c, size) };
    }).Where(r => r != null).ToList();

    /// <summary>"Seen in a match: 11 Dec 2026" under a pro's viewmodel (empty without a date).</summary>
    public static string XhSeenText(ProPlayer p) => ProLook.SeenDate(p, Loc.Culture) is string d ? Loc.F("Seen in a match: {0}", d) : "";

    /// <summary>
    /// An account's group in Apply to accounts for a pro player: "Already has it" when putting the crosshair and viewmodel in changes
    /// nothing; any other can change, also one with no CS2 settings file yet (it gets one with only them).
    /// </summary>
    public static XhFit XhProFitOf(CfgSet set, ProPlayer p)
    {
        var mine = set?.Get(CfgPart.Convars);
        return mine != null && ProLook.Apply(mine, p) is string put && Cs2Config.SameSettings(CfgPart.Convars, put, mine) ? XhFit.Has : XhFit.Can;
    }

    /// <summary>The star on a pro's row: a favourite or not (only on this PC).</summary>
    void XhProStar_Click(object sender, RoutedEventArgs e)
    {
        if (XhOf(sender) is not XhRow { Pro: ProPlayer p } r) return;
        _s.XhProFavourites ??= new();
        _s.XhProFavourites.RemoveAll(n => string.Equals(n, p.Nick, StringComparison.OrdinalIgnoreCase));
        r.Favourite = !r.Favourite;
        if (r.Favourite) _s.XhProFavourites.Add(p.Nick);
        SaveSettings();
        if (XhProFilter.SelectedIndex == 1) ShowXhProList();   // unstarred under Starred: it goes
    }

    /// <summary>⋯ > Save to my crosshairs: the pro's crosshair goes in the list above, under the player's name (rename it there).</summary>
    void XhProSave_Click(object sender, RoutedEventArgs e)
    {
        if (XhOf(sender) is not XhRow { Pro: ProPlayer p } r) return;
        try
        {
            var code = XhCurrent(r.Code);
            if (XhLib.Items.FirstOrDefault(i => XhCurrent(i.Code) == code) is SavedCrosshair had) { Toast(Loc.F("Already saved as \"{0}\".", had.Name), true); return; }
            if (XhLib.Add(p.Nick, code) is not SavedCrosshair it) { Toast(Loc.F("The list is full ({0} crosshairs). Remove one first.", CrosshairLibrary.MaxItems), false); return; }
            Log.Ok($"Crosshairs: saved {p.Nick}'s crosshair as \"{it.Name}\".");
            _xhPicked = it.Name;
            ShowCrosshairs();
            Toast(Loc.F("{0}'s crosshair saved in Crosshairs.", p.Nick), true);
        }
        catch (Exception ex) { Log.Error("Crosshairs: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't save: ") + Cs2ConfigStore.WhyText(ex), Tone.Error); }
    }

    /// <summary>A row of the list (the XhRowBox style's Height).</summary>
    public const double XhRowHeight = 54;
    RowWindow<XhRow> _xhListRows;

    void ShowXhList()
    {
        var q = XhSearch.Text;
        var shown = _xhRows.Where(r => XhMatches(r, q)).ToList();
        // up to 500 saved: only the rows in sight are made (the page took several seconds to open with every row)
        _xhListRows ??= new RowWindow<XhRow>(XhScroll, XhList, XhRowHeight);
        _xhListRows.Show(shown);
        XhNoMatch.Visibility = _xhRows.Count > 0 && shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void XhSearch_Changed(object sender, TextChangedEventArgs e) { if (XhList != null) ShowXhList(); }

    static XhRow XhOf(object sender) => (sender as FrameworkElement)?.DataContext as XhRow;

    // ------------------------------------------------------------ Add crosshair (the paste box)

    void XhAdd_Click(object sender, RoutedEventArgs e)
    {
        var open = XhPasteBox.Visibility != Visibility.Visible;
        XhPasteBox.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (!open) return;
        // A code already on the clipboard goes in by itself
        try { if (XhPasteText.Text.Length == 0 && Clipboard.ContainsText() && CrosshairCode.Find(Clipboard.GetText()) != null) XhPasteText.Text = Clipboard.GetText(); } catch { }
        XhPasteText.Focus();
        XhPasteText.SelectAll();
    }

    void XhPasteCancel_Click(object sender, RoutedEventArgs e)
    {
        XhPasteText.Clear();
        XhPasteBox.Visibility = Visibility.Collapsed;
        FocusLater(XhAddBtn, XhSearch);   // the box goes with the focus in it: back to Add crosshair
    }

    void XhPaste_Changed(object sender, TextChangedEventArgs e)
    {
        if (XhPasteSave == null) return;
        var (code, err, converted) = XhPasteCheck(XhPasteText.Text);
        XhPasteSave.IsEnabled = code != null;
        XhPasteEdge.Visibility = XhPasteErr.Visibility = err != null ? Visibility.Visible : Visibility.Collapsed;
        XhPasteErrText.Text = err ?? "";
        XhPasteOk.Visibility = code != null ? Visibility.Visible : Visibility.Collapsed;
        // A share link brings its name: said before Save, next to the crosshair drawn (an old code's note stays on the right)
        var sharedName = code != null && XhShared(XhPasteText.Text) is ({ } sc, _) ? sc.Name : null;
        XhPasteNote.Text = sharedName != null ? Loc.F("From a share link · “{0}”", sharedName) : Loc.T("Old CSGO code: turned into a CS2 one.");
        XhPasteNote.Foreground = sharedName != null ? Ui.Text : Ui.Faint;
        XhPasteNote.Margin = sharedName != null ? new Thickness(0, 0, 12, 0) : new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(XhPasteNote, sharedName != null ? Dock.Left : Dock.Right);
        XhPasteNote.Visibility = converted || sharedName != null ? Visibility.Visible : Visibility.Collapsed;
        if (code != null && CrosshairCode.TryDecode(code, out var x))
        {
            var c = CrosshairCode.Preview(x);
            XhPasteImg.Source = CrosshairImage(c, 22);
            XhPasteSum.Text = Cs2Config.CrosshairSummary(c);
        }
    }

    void XhPaste_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && XhPasteSave.IsEnabled) { e.Handled = true; XhPasteSave_Click(sender, e); }
        else if (e.Key == Key.Escape) { e.Handled = true; XhPasteCancel_Click(sender, e); }
    }

    void XhPasteSave_Click(object sender, RoutedEventArgs e)
    {
        if (XhSave(XhPasteText.Text) != null) XhPasteCancel_Click(sender, e);
    }

    /// <summary>Saves the code in a paste under the name its words give. Null (and a toast) when it can't.</summary>
    SavedCrosshair XhSave(string text)
    {
        var (code, err, _) = XhPasteCheck(text);
        if (code == null) { if (err != null) Toast(err, false); return null; }
        try
        {
            if (XhLib.Items.FirstOrDefault(i => XhCurrent(i.Code) == code) is SavedCrosshair had)
            {
                _xhPicked = had.Name;
                ShowCrosshairs();
                Toast(Loc.F("Already saved as \"{0}\".", had.Name), true);
                return had;
            }
            var raw = CrosshairCode.Find(text) ?? text.Trim();
            var name = XhShared(text) is ({ } shared, _) && XhCurrent(shared.Code) == code ? shared.Name : XhNameFrom(text, raw);
            if (XhLib.Add(name, code) is not SavedCrosshair it) { Toast(Loc.F("The list is full ({0} crosshairs). Remove one first.", CrosshairLibrary.MaxItems), false); return null; }
            Log.Info($"Crosshairs: saved \"{it.Name}\".");
            _xhPicked = it.Name;
            ShowCrosshairs();
            Toast(Loc.F("Saved as \"{0}\". Rename it from its ⋯.", it.Name), true);
            return it;
        }
        catch (Exception ex) { Log.Error("Crosshairs: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't save: ") + Cs2ConfigStore.WhyText(ex), Tone.Error); return null; }
    }

    // The empty page's own paste field
    void XhEmptyAdd_Click(object sender, RoutedEventArgs e)
    {
        var (code, err, _) = XhPasteCheck(XhEmptyPaste.Text);
        XhEmptyEdge.Visibility = XhEmptyErr.Visibility = code == null ? Visibility.Visible : Visibility.Collapsed;
        XhEmptyErrText.Text = err ?? Loc.T("Paste a crosshair code first.");
        if (code != null && XhSave(XhEmptyPaste.Text) != null) { XhEmptyPaste.Clear(); FocusIfLost(PageCrosshairs, XhAddBtn); }
    }

    void XhEmptyPaste_Changed(object sender, TextChangedEventArgs e)
    {
        if (XhEmptyEdge != null) XhEmptyEdge.Visibility = XhEmptyErr.Visibility = Visibility.Collapsed;
    }

    void XhEmptyPaste_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; XhEmptyAdd_Click(sender, e); }
    }

    // ------------------------------------------------------------ From an account…, Import a list…, Export the list…

    /// <summary>A menu of the accounts with crosshair settings: a click saves that account's crosshair under its name.</summary>
    void XhFrom_Click(object sender, RoutedEventArgs e)
    {
        var lines = new List<object>();
        foreach (var a in _accounts.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            CfgSet set;
            try { if (Cfg.IsLinked(a.SteamId)) continue; set = Cfg.Read(a.SteamId); } catch { continue; }
            if (Cs2Config.CrosshairSummary(set) is not string line) continue;
            var id = a.SteamId;
            // hundreds of accounts: the lines are made as the menu scrolls
            lines.Add(new MenuLine { Text = CfgAccountRow.ShownName(a.Name), Tip = line, Pick = () => XhSaveFromAccount(id), Glyph = "" });
        }
        if (lines.Count == 0) { Toast(Loc.T("No account has crosshair settings yet: open CS2 once with it."), false); return; }
        ListMenu(sender as UIElement, lines).IsOpen = true;
    }

    void XhSaveFromAccount(string steamId)
    {
        // the toasts say the account as it shows now (its login hidden with Hide usernames); the crosshair never keeps the login
        var name = CfgAccountRow.ShownName(CfgName(steamId));
        var label = XhNameForAccount(_accounts.FirstOrDefault(a => a.SteamId == steamId)?.SteamName);
        try
        {
            var set = Cfg.Read(steamId);
            var code = CrosshairCode.FromAccount(set);
            if (code == null) { Toast(Loc.F("{0} has no crosshair settings yet.", name), false); return; }
            if (XhLib.Items.FirstOrDefault(i => XhCurrent(i.Code) == code) is SavedCrosshair had)
            {
                _xhPicked = had.Name;
                if (PageCrosshairs.IsVisible) ShowCrosshairs();
                Toast(Loc.F("Already saved as \"{0}\".", had.Name), true);
                return;
            }
            if (XhLib.AddFromAccount(label, set, null) is not SavedCrosshair it) { Toast(Loc.F("The list is full ({0} crosshairs). Remove one first.", CrosshairLibrary.MaxItems), false); return; }
            Log.Info("Crosshairs: saved the crosshair of an account.");
            _xhPicked = it.Name;
            if (PageCrosshairs.IsVisible) ShowCrosshairs();
            Toast(Loc.F("{0}'s crosshair saved in Crosshairs.", name), true);
        }
        catch (Exception ex) { Log.Error("Crosshairs: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't save: ") + Cs2ConfigStore.WhyText(ex), Tone.Error); }
    }

    void XhListMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.ContextMenu is not ContextMenu m) return;
        m.PlacementTarget = b;
        m.Placement = PlacementMode.Bottom;
        m.IsOpen = true;
    }

    void XhImport_Click(object sender, RoutedEventArgs e)
    {
        if (Rec.On) { Toast(Loc.T("Off in the recording build: Windows' file window isn't filtered. Use the normal app to import."), false); return; }
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("Crosshair list") + " (*.json;*.txt)|*.json;*.txt", Title = Loc.T("Import a list") };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dlg.FileName).Length > 1024 * 1024) { Toast(Loc.T("That file is too big for a crosshair list."), false); return; }
            var found = XhParseList(File.ReadAllText(dlg.FileName));
            if (found.Count == 0) { Toast(Loc.T("No crosshair codes in that file."), false); return; }
            var have = XhLib.Items.Select(i => XhCurrent(i.Code)).ToHashSet();
            var added = 0;
            var full = false;
            foreach (var (name, code) in found)
            {
                var cur = XhCurrent(code);
                if (!have.Add(cur)) continue;
                if (XhLib.Items.Count >= CrosshairLibrary.MaxItems) { full = true; break; }
                if (XhLib.Add(name, cur, save: false) == null) continue;   // a code the list doesn't take
                added++;
            }
            if (added > 0) XhLib.SaveNow();   // the file once, not once per crosshair
            Log.Info($"Crosshairs: imported {Fmt.CountEn(added, "crosshair")} from a list" + (full ? ", the rest didn't fit (the list is full)." : "."));
            ShowCrosshairs();
            Toast(XhImportText(added, full), added > 0 && !full);
        }
        catch (Exception ex) { Log.Warn("Crosshairs import: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't import: ") + Cs2ConfigStore.WhyText(ex), false); }
    }

    /// <summary>
    /// What an import says: how many came in, and that the list is full when a new crosshair didn't fit (with nothing new imported it
    /// is only that, never "saved already"). "Saved already" only when every crosshair of the list was there.
    /// </summary>
    public static string XhImportText(int added, bool full)
    {
        var imported = added == 1 ? Loc.T("Imported 1 crosshair.") : Loc.F("Imported {0} crosshairs.", added);
        var fullText = Loc.F("The list is full ({0} crosshairs). Remove one first.", CrosshairLibrary.MaxItems);
        if (full) return added == 0 ? fullText : imported + " " + fullText;
        return added == 0 ? Loc.T("Every crosshair in that list is saved already.") : imported;
    }

    void XhExport_Click(object sender, RoutedEventArgs e)
    {
        if (Rec.On) { Toast(Loc.T("Off in the recording build: Windows' file window isn't filtered. Use the normal app to export."), false); return; }
        if (XhLib.Items.Count == 0) { Toast(Loc.T("Nothing to export yet."), false); return; }
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = Loc.T("Crosshair list") + " (*.json)|*.json", FileName = "Pickroute crosshairs.json", Title = Loc.T("Export the list") };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            // By handle (SafeFile), as the snapshot export: the folder you pick is one other programs can change
            SafeFile.WriteExport(dlg.FileName, new System.Text.UTF8Encoding(false).GetBytes(XhListJson(XhLib.Items)));
            Log.Ok($"Crosshairs: exported {Fmt.CountEn(XhLib.Items.Count, "crosshair")}.");
            Toast(Loc.F("Exported to {0}. It has each crosshair's name and code, nothing else.", dlg.FileName), true);
        }
        catch (Exception ex) { Log.Error("Crosshairs export: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't export: ") + Cs2ConfigStore.WhyText(ex), Tone.Error); }
    }

    // ------------------------------------------------------------ A row: Copy and ⋯

    void XhRowCopy_Click(object sender, RoutedEventArgs e)
    {
        if (XhOf(sender) is not XhRow r) return;
        Copy(sender, r.Code, Loc.T("Code copied."));   // the row's button: "✓ Copied" on it; the ⋯ menu's line: the toast
    }

    /// <summary>Copies a link to the site's share page with the crosshair's name and code (Core/ShareCode.cs), not the account it came from.</summary>
    void XhRowShare_Click(object sender, RoutedEventArgs e)
    {
        if (XhOf(sender) is not XhRow r) return;
        try
        {
            Clipboard.SetText(ShareCode.CrosshairMessage(new SavedCrosshair { Name = r.Name, Code = r.Code }));
            Toast(Loc.T("Share link copied. Whoever opens it sees the crosshair, and can add it in Pickroute or paste its code in CS2."), true);
        }
        catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
    }

    void XhRowConsole_Click(object sender, RoutedEventArgs e)
    {
        if (XhOf(sender) is not XhRow r || !CrosshairCode.TryDecode(r.Code, out var x)) return;
        // a pro player's: the viewmodel's lines after the crosshair's
        var vm = ProLook.Clamp(r.Pro?.Viewmodel) is ProViewmodel v
            ? $"\nviewmodel_fov \"{ProLook.Num(v.Fov)}\"\nviewmodel_offset_x \"{ProLook.Num(v.X)}\"\nviewmodel_offset_y \"{ProLook.Num(v.Y)}\"\nviewmodel_offset_z \"{ProLook.Num(v.Z)}\"" : "";
        try { Clipboard.SetText(CrosshairCode.ConsoleText(CrosshairCode.ToCs2(x)) + vm); Toast(Loc.T("Console commands copied. Paste them in CS2's console."), true); }
        catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
    }

    void XhRowMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.ContextMenu is not ContextMenu m) return;
        m.DataContext = b.DataContext;
        m.PlacementTarget = b;
        m.Placement = PlacementMode.Bottom;
        m.IsOpen = true;
    }

    async void XhRowRename_Click(object sender, RoutedEventArgs e)
    {
        if (XhOf(sender) is not XhRow r) return;
        DialogInput.Text = r.Name;
        DialogInput.Tag = Loc.T("E.g. Main, Practice, AWP");
        if (!await Ask(Loc.T("Rename crosshair"), Loc.T("The name it has in this list. Only on this PC."), Loc.T("Rename"), Loc.T("Cancel"), inputs: 1, label1: Loc.T("Name"))) return;
        try
        {
            if (XhLib.Rename(r.Name, DialogInput.Text) is not string now) return;
            _xhPicked = now;
            ShowCrosshairs();
        }
        catch (Exception ex) { Toast(Loc.T("Couldn't rename: ") + Cs2ConfigStore.WhyText(ex), false); }
    }

    async void XhRowRemove_Click(object sender, RoutedEventArgs e)
    {
        if (XhOf(sender) is not XhRow r) return;
        if (!await Ask(Loc.T("Remove crosshair"), Loc.F("Remove \"{0}\" from the list? Accounts that have it keep it.", r.Name), Loc.T("Remove"), danger: true)) return;
        try { if (XhLib.Remove(r.Name)) Log.Info($"Crosshairs: removed \"{r.Name}\"."); ShowCrosshairs(); }
        catch (Exception ex) { Toast(Loc.T("Couldn't remove: ") + Cs2ConfigStore.WhyText(ex), false); }
    }

    // ------------------------------------------------------------ Apply to accounts (the panel on the right)

    /// <summary>A click on a row (not on its buttons) opens Apply to accounts for it.</summary>
    void XhRow_Click(object sender, MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d != null && d != sender; d = VisualTreeHelper.GetParent(d))
            if (d is ButtonBase) return;
        if (XhOf(sender) is XhRow r) { _xhOpener = null; OpenXhApply(r); }
    }

    void XhRowApply_Click(object sender, RoutedEventArgs e) { if (XhOf(sender) is XhRow r) { _xhOpener = OpenerOf(sender); OpenXhApply(r); } }

    void OpenXhApply(XhRow r, bool focus = true)
    {
        if (!CrosshairCode.TryDecode(r.Code, out var x)) return;
        if (r.Pro == null) _xhPicked = r.Name;
        foreach (var row in _xhRows.Concat(XhProRows())) row.Selected = row == r;
        _xhApplying = r;
        XhApplyImg.Source = r.Image;
        XhApplyName.Text = r.Name;
        XhApplySum.Text = r.Summary;
        XhApplyVm.Text = r.Pro != null ? Loc.F("viewmodel {0}", r.Viewmodel) : "";
        XhApplyVm.Visibility = r.Pro != null && !string.IsNullOrEmpty(r.Viewmodel) ? Visibility.Visible : Visibility.Collapsed;
        var mainId = _s.ConfigMode == CfgMode.Main ? _s.ConfigMainId : null;
        var has = new List<XhAccRow>();
        var launch = new List<XhAccRow>();
        _xhCan.Clear();
        foreach (var a in _accounts.OrderByDescending(a => a.SteamId == mainId).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            CfgSet set;
            try { if (Cfg.IsLinked(a.SteamId)) continue; set = Cfg.Read(a.SteamId); }   // a folder that is a link is never written
            catch { continue; }
            var fit = r.Pro != null ? XhProFitOf(set, r.Pro) : XhFitOf(set, x);
            var acc = new XhAccRow
            {
                SteamId = a.SteamId, Name = CfgAccountRow.ShownName(a.Name),
                MakeImage = fit == XhFit.NeedsLaunch ? null : () => CrosshairImage(Cs2Config.ReadCrosshair(set), 22),   // drawn when the row shows (none without a file)
                Note = fit == XhFit.NeedsLaunch ? Loc.T("no CS2 settings file yet") : a.SteamId == mainId ? Loc.T("main")
                    : Cfg.HasProLook(a.SteamId, set.Get(CfgPart.Convars)) ? ProTag(Cfg.ProOf(a.SteamId)) : "",
                Ticked = XhTicked,
            };
            (fit == XhFit.Can ? _xhCan : fit == XhFit.Has ? has : launch).Add(acc);
        }
        // only the account in use (or the ones picked at the last Apply) comes ticked; a hidden account in use still counts as in use
        var all = _accounts.Concat(_accHiddenItems).ToList();
        var lastUsed = all.Where(a => a.Meta.LastUsed != null).OrderByDescending(a => a.Meta.LastUsed).FirstOrDefault()?.SteamId;
        var ticks = XhDefaultTicks(_xhCan.Select(a => a.SteamId), _s.XhApplyTo, all.FirstOrDefault(a => a.Active)?.SteamId, lastUsed, all.Count);
        foreach (var a in _xhCan) a.Tick = ticks.Contains(a.SteamId);
        // hundreds of accounts: each group puts in only the rows in sight (2.5 s with 1,000 accounts when every row was made)
        _xhCanRows ??= new RowWindow<XhAccRow>(XhApplyScroll, XhCanList, XhAccRowHeight);
        _xhHasRows ??= new RowWindow<XhAccRow>(XhApplyScroll, XhHasList, XhAccRowHeight);
        _xhLaunchRows ??= new RowWindow<XhAccRow>(XhApplyScroll, XhLaunchList, XhAccRowHeight);
        _xhCanRows.Show(_xhCan);
        _xhHasRows.Show(has);
        _xhLaunchRows.Show(launch);
        XhCanCount.Text = _xhCan.Count.ToString();
        XhHasCount.Text = has.Count.ToString();
        XhLaunchCount.Text = launch.Count.ToString();
        XhCanGroup.Visibility = _xhCan.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        XhHasGroup.Visibility = has.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        XhLaunchGroup.Visibility = launch.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowXhApplyCount();
        ShowXhPanel(true, focus);
    }

    /// <summary>Opens or closes Apply to accounts. Opened, the keyboard goes into it (Tab stays inside, Esc closes it); closed, back to where it came from.</summary>
    void ShowXhPanel(bool open, bool focus = true)
    {
        XhApplyPanel.Visibility = XhDim.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (!open) _xhApplying = null;
        if (!focus) return;
        if (open) FocusLater(XhCloseBtn);
        else FocusLater(_xhOpener, XhAddBtn, XhSearch);
    }

    /// <summary>Esc closes Apply to accounts.</summary>
    void PageCrosshairs_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && XhApplyPanel.Visibility == Visibility.Visible) { ShowXhPanel(false); e.Handled = true; }
    }

    /// <summary>Hide usernames changed with the panel open: the accounts' names again, the ticks as they were.</summary>
    void XhRefreshNames()
    {
        if (_xhApplying is not XhRow r || XhApplyPanel.Visibility != Visibility.Visible) return;
        var ticks = _xhCan.ToDictionary(a => a.SteamId, a => a.Tick);
        OpenXhApply(r, focus: false);
        foreach (var a in _xhCan) if (ticks.TryGetValue(a.SteamId, out var t)) a.Tick = t;
        ShowXhApplyCount();
    }

    void ShowXhApplyCount()
    {
        var n = _xhCan.Count(a => a.Tick);
        var (lead, rest) = XhApplyHint(n, XhCs2Open());
        XhApplyFoot.Inlines.Clear();
        XhApplyFoot.Inlines.Add(new Run(lead) { Foreground = Ui.Text });
        XhApplyFoot.Inlines.Add(new Run(rest));
        XhApplyBtn.Content = XhApplyButton(n);
        XhApplyBtn.IsEnabled = n > 0;
    }

    /// <summary>An account's tick changed (a click, the keyboard, or a screen reader's Toggle, which never raises Click): the foot and Apply to N once.</summary>
    void XhTicked(XhAccRow a)
    {
        if (_xhCountQueued) return;
        _xhCountQueued = true;
        Dispatcher.BeginInvoke(() => { _xhCountQueued = false; ShowXhApplyCount(); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    void XhAll_Click(object sender, RoutedEventArgs e) { foreach (var a in _xhCan) a.Tick = true; ShowXhApplyCount(); }

    void XhNone_Click(object sender, RoutedEventArgs e) { foreach (var a in _xhCan) a.Tick = false; ShowXhApplyCount(); }

    void XhPanelClose_Click(object sender, RoutedEventArgs e) => ShowXhPanel(false);

    void XhDim_MouseDown(object sender, MouseButtonEventArgs e) => ShowXhPanel(false);

    void XhApply_Click(object sender, RoutedEventArgs e)
    {
        if (_xhApplying is not XhRow r || XhOff()) return;
        var targets = _xhCan.Where(a => a.Tick).Select(a => a.SteamId).ToList();
        if (targets.Count == 0) { Toast(Loc.T("Tick the accounts that get it."), false); return; }
        // the next Apply opens with these ticked (those that can change then)
        _s.XhApplyTo = targets.ToList();
        SaveSettings();
        List<CfgResult> results;
        // a pro player: the crosshair and the viewmodel, and the account remembers whose they are (the sync keeps them)
        try { results = r.Pro is ProPlayer p ? Cfg.ApplyPro(p, targets, NewSyncId()) : Cfg.ApplyCrosshair(r.Code, targets, NewSyncId(), r.Name); }
        catch (Exception ex) { Log.Error("Crosshairs: " + Cs2ConfigStore.Why(ex)); Toast(Loc.T("Couldn't apply: ") + Cs2ConfigStore.WhyText(ex), Tone.Error); return; }
        var jobs = targets.Select(t => new CfgJob { Target = t, Crosshair = r.Code, CrosshairName = r.Name, Pro = r.Pro?.Nick }).ToList();
        if (r.Pro != null) { KeepProLooks(results, r.Pro); ReportCfg(results, CfgTrigger.Pro, false, jobs); }
        else ReportCfg(results, CfgTrigger.Crosshair, false, jobs);
        int copied = results.Count(x => x.Outcome == CfgOutcome.Copied), queued = results.Count(x => x.Outcome == CfgOutcome.Queued),
            failed = results.Count(x => x.Outcome is CfgOutcome.Failed or CfgOutcome.Skipped);
        Toast(XhAppliedText(r.Name, copied, queued, failed), failed == 0);
        ShowXhPanel(false);
        ShowCrosshairs();
    }

    // ------------------------------------------------------------ Configs: an account's ⋯ (Save crosshair to library, Copy crosshair code)

    void CfgRowSaveXh_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CfgAccountRow r) XhSaveFromAccount(r.SteamId);
    }

    void CfgRowCopyXh_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CfgAccountRow r) return;
        try
        {
            if (CrosshairCode.FromAccount(Cfg.Read(r.SteamId)) is not string code) { Toast(Loc.F("{0} has no crosshair settings yet.", r.Name), false); return; }
            Clipboard.SetText(code);
            Toast(Loc.T("Code copied."), true);
        }
        catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
    }
}

/// <summary>A saved crosshair on the Crosshairs page.</summary>
public sealed class XhRow : Observable
{
    bool _selected;
    public string Name { get; init; }
    public string Code { get; init; }
    /// <summary>"length 6 · gap 1 · thick 1 · green", as Configs says an account's crosshair.</summary>
    public string Summary { get; init; }
    /// <summary>A row of Pro players: the player (null for a saved crosshair), and the viewmodel's numbers ("FOV 68 · 2.5 / 0 / -1.5").</summary>
    public ProPlayer Pro { get; init; }
    public string Viewmodel { get; init; }
    public string Seen { get; init; }
    bool _favourite;
    /// <summary>A pro starred as a favourite (Configs > Sync > New accounts can pick among them).</summary>
    public bool Favourite { get => _favourite; set => Set(ref _favourite, value); }
    public string StarName => Loc.F("Favourite: {0}", Name);
    ImageSource _image, _small;
    public ImageSource Image { get => _image ??= MakeImage?.Invoke(36); init => _image = value; }
    public ImageSource Small { get => _small ??= MakeImage?.Invoke(22); init => _small = value; }
    /// <summary>Draws the crosshair at a size (36 for the list, 22 small) the first time it is shown: 500 saved made 1,000 pictures first.</summary>
    public Func<int, ImageSource> MakeImage { get; init; }
    /// <summary>The row picked last: Lift, as the row under the pointer.</summary>
    public bool Selected { get => _selected; set => Set(ref _selected, value); }
    /// <summary>The row's buttons for a screen reader: which crosshair.</summary>
    public string ApplyName => Loc.F("Apply {0} to accounts", Name);
    public string CopyName => Loc.F("Copy the code of {0}", Name);
    public string MoreName => Loc.F("More: {0}", Name);
}

/// <summary>An account in Apply to accounts.</summary>
public sealed class XhAccRow : Observable
{
    bool _tick;
    public string SteamId { get; init; }
    public string Name { get; init; }
    public string Note { get; init; }
    ImageSource _image;
    public ImageSource Image { get => _image ??= MakeImage?.Invoke(); init => _image = value; }
    /// <summary>Draws the account's crosshair the first time the row is shown (hundreds of accounts: only the rows in sight).</summary>
    public Func<ImageSource> MakeImage { get; init; }
    /// <summary>The tick. A change, however it comes (a click, the keyboard, a screen reader's Toggle), calls <see cref="Ticked"/>.</summary>
    public bool Tick { get => _tick; set { if (Set(ref _tick, value)) Ticked?.Invoke(this); } }
    /// <summary>The page's handler for a changed tick (set last when the row is made, so making it calls nothing).</summary>
    public Action<XhAccRow> Ticked { get; init; }
}
