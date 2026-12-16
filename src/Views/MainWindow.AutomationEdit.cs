using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

// Automations, yours: each one a row (the three ready-made ones and the ones you made), and the editor that opens under the row being
// edited or for New automation. The editor works on a copy (_autoDraft): Save puts it in the list, Cancel forgets it. Its three blocks
// are the sentence's: When (what starts it), Only if (what must be true), Do (the steps, in order). Nothing here can lower protection:
// the actions are the catalog's, and a step that cuts the connection asks for your yes once, when it is saved or turned on.
public partial class MainWindow
{
    /// <summary>The automation being edited (a copy) and the key of the one it came from (null: a new one).</summary>
    AutoSetup _autoDraft;
    string _autoEditKey;
    bool _autoEditNew;
    /// <summary>The rows whose Test answer is open, and that answer (made on the click, never on a redraw: a Test is recorded).</summary>
    readonly Dictionary<string, (List<string> Lines, bool? Would)> _autoTests = new();
    /// <summary>Set by a Start Idle step's "Pick in Idle": back on this page, Idle's ticked games become that step's.</summary>
    int _autoChoosingStep = -1;
    /// <summary>New automation's templates: the one picked (Start from scratch until one is), and whether they show or are one line.</summary>
    string _autoFromChosen;
    bool _autoFromOpen = true;
    /// <summary>Save found a chain with no servers: the chain's own line says so (not only a toast).</summary>
    bool _autoChainSaveTried;

    // ------------------------------------------------------------ The rows

    /// <summary>Yours, in order: the three ready-made ones (as saved, or as they come), then the ones you made.</summary>
    public static List<AutoSetup> MineInOrder(IReadOnlyList<AutoSetup> saved)
    {
        var list = new List<AutoSetup>();
        foreach (var t in AutoCatalog.Templates)
            list.Add(saved.FirstOrDefault(s => s != null && s.Id == null && s.Template == t.Id) ?? new AutoSetup { Template = t.Id });
        list.AddRange(saved.Where(s => s?.Id != null));
        return list;
    }

    AutoSetup AutoSetupByKey(string key) => AutoSetups.FirstOrDefault(s => s?.Key == key);

    string PresetName(Guid? id) => RegionPresets.OnStart((_cs2Regions?.Settings.RegionPresets ?? _s.RegionPresets).Where(p => p != null).ToList(), id)?.Name;

    string AccountName(string steamId) => _accounts.FirstOrDefault(a => a.SteamId == steamId)?.Name;

    /// <summary>The rows of Yours, split around the one being edited (the editor sits between the two lists).</summary>
    void ShowMineRows(DateTime now)
    {
        var rows = MineInOrder(AutoSetups).Select(s => MineRow(s, now)).ToList();
        var at = _autoEditKey == null ? (_autoEditNew ? rows.Count - 1 : -1) : rows.FindIndex(r => r.Key == _autoEditKey);
        if (_autoDraft != null && !_autoEditNew && at < 0) { CloseAutoEditor(); at = -1; }
        AutoMineAbove.ItemsSource = at < 0 ? rows : rows.Take(at + 1).ToList();
        AutoMineBelow.ItemsSource = at < 0 ? null : rows.Skip(at + 1).ToList();
        AutoEditor.Visibility = _autoDraft != null ? Visibility.Visible : Visibility.Collapsed;
    }

    AutoMineRow MineRow(AutoSetup s, DateTime now)
    {
        var t = AutoCatalog.Of(s.Clamp());
        var name = AutoName(s);
        var (chip, look) = AutoStateChip(s.On, s.Paused, false);
        var r = _autoTrace.Last(s.Key);
        return new AutoMineRow
        {
            Key = s.Key, Name = name, On = s.On && !s.Paused, Mine = s.Id != null,
            Chip = chip, ChipBrush = look switch { AutoChip.On => Ui.Good, AutoChip.Warn => Ui.Warn, _ => Ui.Muted },
            Parts = RowParts(t, s, PresetName, AccountName),
            // running now (a wait of minutes, a join): said, so it never reads as "Never ran" while it works
            Last = s.Paused ? Loc.F("Stopped after {0} failures in a row. Turn it on again.", AutoEngine.BreakAfter)
                : Auto.RunningStep(s.Key) is { } step ? RunningText(step) : AutoLastText(r, now),
            LastBrush = s.Paused ? Ui.Warn : Auto.RunningStep(s.Key) != null ? Ui.Info : AutoBrush(r?.End),
            Editing = _autoDraft != null && !_autoEditNew && _autoEditKey == s.Key,
            Test = _autoTests.TryGetValue(s.Key, out var test) ? test : null,
        };
    }

    /// <summary>
    /// A row's sentence, and after it, for one that can't run with the window hidden (<see cref="AutoCatalog.NeedsWindow"/>, like A
    /// match ends > Change IP), that it needs your yes on screen: whoever plays with the app in the notification area knows before.
    /// </summary>
    public static List<(string Text, bool Strong)> RowParts(AutoTemplate t, AutoSetup s, Func<Guid?, string> preset, Func<string, string> account = null)
    {
        var parts = AutoCatalog.Describe(t, s, preset, account);
        if (AutoCatalog.NeedsWindow(t)) parts.Add((" " + AutoCatalog.HiddenNote, false));
        return parts;
    }

    /// <summary>The name shown: yours, or the template's in the app's language.</summary>
    static string AutoName(AutoSetup s) => s.Name ?? Loc.T(AutoCatalog.Find(s.Template)?.Name ?? "My automation");

    void AutoRowLine_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBlock tb || tb.DataContext is not AutoMineRow r) return;
        tb.Inlines.Clear();
        // what you can change a little brighter, never bold (a sentence full of bold reads like a machine wrote it)
        foreach (var (text, strong) in r.Parts)
            tb.Inlines.Add(new Run(text) { Foreground = strong ? Ui.Info : Ui.Muted });
    }

    void AutoRowTestBox_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBlock tb || tb.DataContext is not AutoMineRow { Test: { } test }) return;
        FillTestBox(tb, test.Lines, test.Would);
    }

    /// <summary>
    /// Test's answer: the verdict first in SemiBold (green when it would run, grey when not; the app's own: "Only a test" in Info),
    /// then what it checked and would do, and for yours "Only a test: nothing changed." last in Faint.
    /// </summary>
    static void FillTestBox(TextBlock box, List<string> lines, bool? would)
    {
        box.Inlines.Clear();
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0) box.Inlines.Add(new LineBreak());
            var run = new Run(lines[i]);
            if (i == 0) { run.FontWeight = FontWeights.SemiBold; run.Foreground = would switch { true => Ui.Good, false => Ui.Muted, _ => Ui.Info }; }
            else if (would != null && i == lines.Count - 1) run.Foreground = Ui.Faint;
            box.Inlines.Add(run);
        }
    }

    static string KeyOf(object sender) => ((sender as FrameworkElement)?.DataContext as AutoMineRow)?.Key;

    /// <summary>A row's switch. A step that changes the IP asks first, with what it will do; turning it on again forgets the failures.</summary>
    async void AutoRowOn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box || KeyOf(sender) is not string key) return;
        var s = AutoSetupByKey(key) ?? (AutoCatalog.Find(key) != null ? AutoSetupOf(key) : null);
        if (s == null || AutoCatalog.Of(s) is not { } t) { box.IsChecked = false; return; }
        if (box.IsChecked != true)
        {
            s.On = false;
            Log.Info($"Automation \"{Loc.En(AutoName(s))}\" turned off.");
        }
        else if (!await TurnOnAuto(s, t))
        {
            box.IsChecked = false;
            return;
        }
        SaveSettings();
        ShowAutomationsPage();
    }

    /// <summary>
    /// Turns one on: a Start Idle step with no games sends you to pick them; a step that cuts the connection asks first, with what
    /// it will do. False: it stays off.
    /// </summary>
    async Task<bool> TurnOnAuto(AutoSetup s, AutoTemplate t)
    {
        if (s.Steps == null && s.Template == "idle" && s.Games.Count == 0) TakeIdleGames(s);
        if (t.Steps.Any(x => x.Action == AutoCatalog.Idle && (x.Games?.Count ?? s.Games.Count) == 0))
        {
            Toast(Loc.T("Tick the games on Idle first, then turn this on."), Tone.Warn, Loc.T("Open Idle"), () => { ShowPage("Idle"); return Task.CompletedTask; });
            return false;
        }
        // a chain with no servers (one pasted from a text, before you picked them) would never move you: pick them first
        if (ChainMissing(t))
        {
            Toast(Loc.T("Pick the servers of its chain first, then turn this on."), Tone.Warn, Loc.T("Edit"), () =>
            {
                if (AutoSetupByKey(s.Key) is { } saved) OpenAutoEditor(Spelled(saved), saved.Key, isNew: false);
                return Task.CompletedTask;
            });
            return false;
        }
        // and "a full server you watch" with none to watch would never start
        if (WatchMissing(t, s))
        {
            Toast(Loc.T("Pick the servers it watches first, then turn this on."), Tone.Warn, Loc.T("Edit"), () =>
            {
                if (AutoSetupByKey(s.Key) is { } saved) OpenAutoEditor(Spelled(saved), saved.Key, isNew: false);
                return Task.CompletedTask;
            });
            return false;
        }
        if (t.Level >= AutoLevel.MovesServer && !await Ask(Loc.F("Turn on {0}?", AutoName(s)), AutoWhatItDoes(t, s), Loc.T("Turn on"), Loc.T("Keep off")))
            return false;
        s.On = true;
        s.Agreed = t.Level >= AutoLevel.MovesServer || s.Agreed;
        if (t.Level >= AutoLevel.MovesServer) Auto.AgreedHere(s.Key);
        s.Paused = false;
        Auto.Reset(s.Key);
        Log.Info($"Automation \"{Loc.En(AutoName(s))}\" turned on.");
        return true;
    }

    /// <summary>Test: what it would do now, under its row, and Hide test to close it. Nothing is changed and nothing is counted.</summary>
    void AutoRowTest_Click(object sender, RoutedEventArgs e)
    {
        if (KeyOf(sender) is not string key) return;
        if (!_autoTests.Remove(key))
        {
            var s = AutoSetupByKey(key) ?? MineInOrder(AutoSetups).FirstOrDefault(x => x.Key == key);
            if (s == null) return;
            _autoTests[key] = AutoTestOf(s);
            Log.Info($"Automations: Test ({key}), nothing changed.");
        }
        ShowAutomationsPage();
    }

    /// <summary>Test's lines for one of yours: as if it happened now, each condition, each step, and whether it would run.</summary>
    (List<string> Lines, bool? Would) AutoTestOf(AutoSetup s)
    {
        s = s.Clamp();
        if (AutoCatalog.Of(s) is not { } t) return ([Loc.T("It has no steps yet."), Loc.T("Only a test: nothing changed.")], false);
        // the yes it really has: one that changes the IP without it says so in the verdict, and still lists its steps
        var run = Auto.Test(s, AutoPretend(t, s));
        // the verdict first, then why: what it checked and what it would do, as if it happened now
        var lines = new List<string> { PreviewResult(run), Loc.F("If {0} now:", AutoCatalog.TriggerText(t, s)) };
        lines.AddRange(TestSteps(run));
        lines.Add(Loc.T("Only a test: nothing changed."));
        return (lines, run.End == RunEnd.Done);
    }

    /// <summary>
    /// What a test read and would do: each check with ✓ or ✗; the steps with › when it would run, and when it wouldn't, without their
    /// "Would:" (so a "Would warn you" never reads against "Wouldn't run now"): a real run does the steps before the first ✗ and stops
    /// there, so those go under "Steps that would still run first:" and only the ones after it under "Steps that would be skipped:".
    /// </summary>
    public static List<string> TestSteps(AutoRun run)
    {
        var o = run.Lines.Where(l => l.Ok != null).Select(l => (l.Ok == true ? "✓ " : "✗ ") + l.Text).ToList();
        var steps = run.Lines.Where(l => l.Ok == null).Select(l => l.Text).ToList();
        if (steps.Count == 0) return o;
        if (run.End == RunEnd.Done) { o.AddRange(steps.Select(x => "› " + x)); return o; }
        var would = Loc.F("Would: {0}", "");
        string Step(string x) => "› " + (would.Length > 0 && x.StartsWith(would, StringComparison.Ordinal) ? Cap(x[would.Length..]) : x);
        var stop = Math.Max(0, run.Lines.FindIndex(l => l.Ok == false));
        var first = run.Lines.Take(stop).Where(l => l.Ok == null).Select(l => Step(l.Text)).ToList();
        var skipped = run.Lines.Skip(stop).Where(l => l.Ok == null).Select(l => Step(l.Text)).ToList();
        if (first.Count > 0) { o.Add(Loc.T("Steps that would still run first:")); o.AddRange(first); }
        if (skipped.Count > 0) { o.Add(Loc.T("Steps that would be skipped:")); o.AddRange(skipped); }
        return o;
    }

    /// <summary>A copy through settings.json's own form (what is saved is what is copied).</summary>
    static AutoSetup CloneAuto(AutoSetup s, bool? agreed = null)
    {
        var c = JsonSerializer.Deserialize<AutoSetup>(JsonSerializer.Serialize(s));
        if (agreed is { } a) c.Agreed = a;
        return c;
    }

    /// <summary>Edit opens the editor under the row (Close shuts it, as Cancel).</summary>
    void AutoRowEdit_Click(object sender, RoutedEventArgs e)
    {
        if (KeyOf(sender) is not string key) return;
        if (_autoDraft != null && !_autoEditNew && _autoEditKey == key) { CloseAutoEditor(); ShowAutomationsPage(); return; }
        var s = AutoSetupByKey(key) ?? MineInOrder(AutoSetups).FirstOrDefault(x => x.Key == key);
        if (s == null) return;
        OpenAutoEditor(Spelled(s), key, isNew: false);
    }

    /// <summary>
    /// The automation with every piece written out (its trigger, conditions and steps with their own values), so the editor shows the
    /// ready-made one as it runs and changes it as one of yours.
    /// </summary>
    public static AutoSetup Spelled(AutoSetup s)
    {
        var c = CloneAuto(s.Clamp());
        if (AutoCatalog.Of(c) is not { } t) { c.Trigger ??= AutoTrigger.Cs2Opened; c.Steps ??= new(); c.Conditions ??= new(); return c; }
        c.Trigger = t.Trigger;
        c.Closes = t.Closes;
        c.AnyKick = t.AnyKick;
        // Idle's own condition (games picked, Idle on in Modules) is read by its step when it runs: not a chip to take out
        c.Conditions = t.Conditions.Where(x => x != AutoCatalog.IdleReady).ToList();
        c.PerHour = t.MaxPerHour;
        c.Steps = t.Steps.Select(x => new AutoStepSetup
        {
            Action = x.Action, AfterMatch = x.AfterMatch,
            Preset = x.Action == AutoCatalog.Preset ? x.Preset ?? s.Preset : null,
            Minutes = x.Action == AutoCatalog.Wait ? x.Minutes ?? s.WaitMinutes : null,
            Games = x.Action == AutoCatalog.Idle ? (x.Games ?? s.Games).ToList() : null,
        }).ToList();
        // the server steps' own values (a ready-made one has none of them; one of yours keeps its chain)
        for (var i = 0; i < c.Steps.Count; i++)
        {
            var x = t.Steps[i];
            if (x.Action == AutoCatalog.WaitGone) c.Steps[i].Minutes = x.Minutes ?? 30;
            if (x.Action == AutoCatalog.WaitSlot) c.Steps[i].Minutes = x.Minutes ?? 10;
            if (x.Action != AutoCatalog.NextServer) continue;
            c.Steps[i].Chain = x.Chain?.ToList() ?? new();
            c.Steps[i].MinPlayers = x.MinPlayers;
            c.Steps[i].MinSlots = x.MinSlots;
            c.Steps[i].Fullest = x.Fullest;
            c.Steps[i].Maps = x.Maps?.ToList();
        }
        return c;
    }

    /// <summary>The … menu: Duplicate; for the ready-made ones Back to how it came, for yours Delete.</summary>
    void AutoRowMore_Click(object sender, RoutedEventArgs e)
    {
        if (KeyOf(sender) is not string key) return;
        var s = AutoSetupByKey(key) ?? MineInOrder(AutoSetups).FirstOrDefault(x => x.Key == key);
        if (s == null) return;
        var lines = new List<object>
        {
            new MenuLine { Text = Loc.T("Duplicate"), Glyph = "\uE8C8", Pick = () => DuplicateAuto(s) },
            new MenuLine { Text = Loc.T("Copy as text"), Glyph = "\uEDE1", Pick = () => CopyAutoText(s) },
        };
        if (s.Id == null) lines.Add(new MenuLine { Text = Loc.T("Back to how it came"), Glyph = "\uE7A7", Pick = () => _ = ResetAuto(s) });
        else lines.Add(new MenuLine { Text = Loc.T("Delete"), Glyph = "\uE74D", Pick = () => _ = DeleteAuto(s) });
        ListMenu(sender as UIElement, lines).IsOpen = true;
    }

    /// <summary>A new id for one you made: a letter and 8 of a Guid (settings.json reads ids of letters, digits and dashes).</summary>
    static string NewAutoId() => "a" + Guid.NewGuid().ToString("N")[..8];

    void DuplicateAuto(AutoSetup s)
    {
        var c = Spelled(s);
        c.Id = NewAutoId();
        c.Name = Loc.F("{0} (copy)", AutoName(s));
        c.On = c.Agreed = c.Paused = false;
        c.Clamp();
        var i = AutoSetups.IndexOf(s);
        if (i < 0 || s.Id == null) AutoSetups.Add(c); else AutoSetups.Insert(i + 1, c);
        SaveSettings();
        Log.Info($"Automation \"{Loc.En(AutoName(s))}\" duplicated.");
        OpenAutoEditor(CloneAuto(c), c.Key, isNew: false);
    }

    async Task ResetAuto(AutoSetup s)
    {
        if (!await Ask(Loc.F("Put {0} back as it came?", AutoName(s)), Loc.T("Your changes to it go, and it turns off. Its history stays."), Loc.T("Put back"), Loc.T("Cancel"))) return;
        var i = AutoSetups.IndexOf(s);
        var fresh = new AutoSetup { Template = s.Template };
        if (i >= 0) AutoSetups[i] = fresh; else AutoSetups.Add(fresh);
        Auto.Reset(s.Key);
        if (_autoEditKey == s.Key) CloseAutoEditor();
        _autoTests.Remove(s.Key);
        SaveSettings();
        Log.Info($"Automation \"{Loc.En(AutoName(fresh))}\" put back as it came.");
        ShowAutomationsPage();
    }

    async Task DeleteAuto(AutoSetup s)
    {
        if (!await Ask(Loc.F("Delete {0}?", AutoName(s)), Loc.T("It stops and leaves your list. Its history stays until the app closes."), Loc.T("Delete"), Loc.T("Cancel"), danger: true)) return;
        AutoSetups.Remove(s);
        Auto.Reset(s.Key);
        if (_autoEditKey == s.Key) CloseAutoEditor();
        _autoTests.Remove(s.Key);
        SaveSettings();
        Log.Info($"Automation \"{Loc.En(AutoName(s))}\" deleted.");
        ShowAutomationsPage();
    }

    // ------------------------------------------------------------ As text: Copy as text, Paste automation, Text for your AI (AutoText.cs)

    /// <summary>A next-server step with no servers in its chain: it would never move you, so it isn't turned on until you pick them.</summary>
    public static bool ChainMissing(AutoTemplate t) => t?.Steps.Any(x => x.Action == AutoCatalog.NextServer && (x.Chain?.Count ?? 0) == 0) == true;

    /// <summary>"A full server you watch has a free slot" with no servers to watch: it would never start, so it isn't turned on until you pick them.</summary>
    public static bool WatchMissing(AutoTemplate t, AutoSetup s) => t?.Trigger == AutoTrigger.SlotOpened && (s?.Servers?.Count ?? 0) == 0;

    /// <summary>What a pasted text is read against: your servers, presets, saved accounts and flag labels.</summary>
    AutoText.Place AutoPlace() => new(
        _servers.Select(x => x.Key).Where(k => k != null).ToHashSet(),
        (_cs2Regions?.Settings.RegionPresets ?? _s.RegionPresets).Where(p => !string.IsNullOrWhiteSpace(p?.Name)).GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase),
        _accounts.Where(a => !string.IsNullOrWhiteSpace(a.Name) && a.SteamId != null).GroupBy(a => a.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().SteamId, StringComparer.OrdinalIgnoreCase),
        _flags.Select(f => f.Label).Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToList());

    /// <summary>The … menu's Copy as text: the automation in the text form, to keep, share or give to your AI to change.</summary>
    void CopyAutoText(AutoSetup s)
    {
        Copy(AutoText.Write([s], PresetName, AccountName), Loc.T("Copied as text. Paste automation reads it back."));
        Log.Info($"Automation \"{Loc.En(AutoName(s))}\" copied as text.");
    }

    /// <summary>
    /// Text for your AI: the guide (docs/AUTOMATIONS-FOR-AI.md, inside the app) with your servers, flag labels and presets after it.
    /// Your accounts and players' names never go in it.
    /// </summary>
    void AutoForAi_Click(object sender, RoutedEventArgs e)
    {
        var presets = (_cs2Regions?.Settings.RegionPresets ?? _s.RegionPresets).Where(p => p != null).Select(p => p.Name);
        var text = AutoText.ForAi(AutoText.Guide(), _servers.Select(x => (string.IsNullOrWhiteSpace(x.Label) ? x.ServerName : x.Label, x.Key)), _flags.Select(f => f.Label), presets);
        Copy(sender, text, Loc.T("Copied. Paste it into your AI chat, say what you want, then copy its answer and press Paste automation."));
        Log.Info("Automations: copied the text for an AI (the guide, the servers of the list, flag labels, preset names).");
    }

    /// <summary>
    /// Paste automation: reads the clipboard (the AI's whole answer, or only its JSON). Any problem: said in plain words, with Copy for
    /// my AI to send them back, and nothing is added. Else what each one will do, and only on your yes are they added, all off.
    /// </summary>
    async void AutoPaste_Click(object sender, RoutedEventArgs e)
    {
        string clip = null;
        try { if (Clipboard.ContainsText()) clip = Clipboard.GetText(); } catch { }
        if (string.IsNullOrWhiteSpace(clip) || AutoText.JsonPart(clip) == null)
        {
            Toast(Loc.T("Copy the automation your AI wrote first (its whole answer is fine), then press Paste automation."), Tone.Warn);
            return;
        }
        var read = AutoText.Read(clip, AutoPlace(), NewAutoId);
        if (!read.Ok)
        {
            Log.Info($"Automations: a pasted text wasn't added ({read.Problems.Count} problems).");
            if (await Ask(Loc.T("This automation can't be added"), string.Join("\n", read.Problems.Select(p => "• " + p)) + "\n\n" + Loc.T("Nothing was added. Copy these for your AI, paste them into the chat, and paste its new answer here."),
                Loc.T("Copy for my AI"), Loc.T("Close")))
                Copy(AutoText.ProblemsForAi(read.Problems), Loc.T("Copied. Paste it into the chat with your AI."));
            return;
        }
        var n = read.Automations.Count;
        if (!await Ask(n == 1 ? Loc.F("Add {0}?", read.Automations[0].Name) : Loc.F("Add these {0} automations?", n),
            AutoText.Preview(read.Automations, PresetName, AccountName, read.Notes), n == 1 ? Loc.T("Add it") : Loc.T("Add them"), Loc.T("Cancel"))) return;
        foreach (var s in read.Automations) AutoSetups.Add(s);
        SaveSettings();
        foreach (var s in read.Automations)
            Log.Info($"Automation \"{Loc.En(s.Name)}\" added from a pasted text, off: {string.Concat(AutoCatalog.Describe(AutoCatalog.Of(s), s, PresetName).Select(x => x.Text))}");
        ShowAutomationsPage();
        Toast(n == 1 ? Loc.F("{0} added, off: turn it on with its switch.", read.Automations[0].Name) : Loc.F("{0} automations added, off: turn each one on with its switch.", n), true);
    }

    /// <summary>New automation: the editor at the end of Yours, starting empty (CS2 opens, warn me); Start from fills it from a ready one.</summary>
    void AutoNew_Click(object sender, RoutedEventArgs e)
    {
        var s = new AutoSetup { Id = NewAutoId(), Trigger = AutoTrigger.Cs2Opened, Conditions = new(), Steps = [new() { Action = AutoCatalog.Notify }] };
        OpenAutoEditor(s, null, isNew: true);
    }

    // ------------------------------------------------------------ The editor

    void OpenAutoEditor(AutoSetup draft, string key, bool isNew)
    {
        _autoDraft = draft;
        _autoEditKey = key;
        _autoEditNew = isNew;
        _autoChoosingStep = -1;
        _autoChainSaveTried = false;
        _autoFromChosen = Loc.T("Start from scratch");
        _autoFromOpen = true;
        AutoEdName.Text = isNew && draft.Name == null ? "" : AutoName(draft);
        AutoEdFromBlock.Visibility = isNew ? Visibility.Visible : Visibility.Collapsed;
        AutoEdNewHead.Visibility = isNew ? Visibility.Visible : Visibility.Collapsed;
        AutoEdSave.Content = isNew ? Loc.T("Save and turn on") : Loc.T("Save");
        if (isNew) { FillAutoFrom(); ShowAutoFrom(); }
        FillAutoEditor();
        ShowAutomationsPage();
        AutoEditor.BringIntoView();
    }

    void CloseAutoEditor()
    {
        _autoDraft = null;
        _autoEditKey = null;
        _autoEditNew = false;
        _autoChoosingStep = -1;
        _autoChainSaveTried = false;
        if (AutoEditor != null) AutoEditor.Visibility = Visibility.Collapsed;
    }

    void AutoEdCancel_Click(object sender, RoutedEventArgs e)
    {
        CloseAutoEditor();
        ShowAutomationsPage();
    }

    /// <summary>
    /// The editor's keys, with the keyboard in it: Esc cancels (as Cancel), Enter in Name saves (as Save). Never with a layer, the
    /// bell, the search or Quick actions open over the page, nor while a box's list or a menu of the editor is open (Esc closes that).
    /// </summary>
    public static bool EditorKeyActs(bool overPage, bool listOpen) => !overPage && !listOpen;

    void AutoEditor_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_autoDraft == null || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.None) return;
        if (e.Key is not (System.Windows.Input.Key.Escape or System.Windows.Input.Key.Enter)) return;
        if (!EditorKeyActs(LayerOpen() || NoticePop.IsOpen || SearchPop.IsOpen || QuickMenu.IsOpen, InOpenList(e.OriginalSource as DependencyObject))) return;
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            var (key, wasNew) = (_autoEditKey, _autoEditNew);
            AutoEdCancel_Click(this, null);
            FocusAfterEditor(key, wasNew);
        }
        else if (System.Windows.Input.Keyboard.FocusedElement == AutoEdName)
        {
            e.Handled = true;
            AutoEdSave_Click(AutoEdSave, null);
        }
    }

    /// <summary>The key comes from an open box's list or a menu (their own Esc and Enter come first).</summary>
    bool InOpenList(DependencyObject d)
    {
        if (AllInside<ComboBox>(AutoEditor).Any(c => c.IsDropDownOpen)) return true;
        for (var p = d; p != null; p = (p is Visual ? VisualTreeHelper.GetParent(p) : null) ?? LogicalTreeHelper.GetParent(p))
            if (p is System.Windows.Controls.ContextMenu or System.Windows.Controls.MenuItem or System.Windows.Controls.Primitives.Popup) return true;
        return false;
    }

    /// <summary>After Esc the keyboard goes back to where the editor opened from: the row's Edit, or New automation.</summary>
    void FocusAfterEditor(string key, bool wasNew)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var edit = wasNew || key == null ? null : AllInside<Button>(AutoMineAbove).FirstOrDefault(b => b.DataContext is AutoMineRow r && r.Key == key
                && System.Windows.Automation.AutomationProperties.GetName(b) == r.EditName);
            if (edit != null) edit.Focus(); else AutoNewBtn.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The controls of a kind drawn inside an element, in order.</summary>
    static IEnumerable<T> AllInside<T>(DependencyObject d) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var x in AllInside<T>(c)) yield return x;
        }
    }

    /// <summary>Change, on "Template: … · Change": the templates again, the keyboard on the one picked.</summary>
    void AutoEdFromChange_Click(object sender, RoutedEventArgs e)
    {
        _autoFromOpen = true;
        ShowAutoFrom();
        Dispatcher.BeginInvoke(() => (AutoEdFrom.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == _autoFromChosen) ?? AutoEdFrom.Children.OfType<Button>().FirstOrDefault())?.Focus(),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The templates open (the one picked in the chosen look) or closed to one line.</summary>
    void ShowAutoFrom()
    {
        AutoEdFrom.Visibility = AutoEdFromHead.Visibility = _autoFromOpen ? Visibility.Visible : Visibility.Collapsed;
        AutoEdFromChosen.Visibility = _autoFromOpen ? Visibility.Collapsed : Visibility.Visible;
        AutoEdFromName.Text = _autoFromChosen;
        foreach (var b in AutoEdFrom.Children.OfType<Button>())
        {
            var on = (string)b.Tag == _autoFromChosen;
            b.Style = (Style)AutoEdFrom.FindResource(on ? "AutoPillOn" : "Pill");
            System.Windows.Automation.AutomationProperties.SetItemStatus(b, on ? Loc.T("Chosen") : "");
        }
    }

    /// <summary>
    /// Start from: the ready ones (their pieces fill the editor; the name stays yours if you typed one) and Empty. The one picked has
    /// the chosen look; after a pick they close to "Template: … · Change".
    /// </summary>
    void FillAutoFrom()
    {
        AutoEdFrom.Children.Clear();
        void Add(string text, Func<AutoSetup> make)
        {
            var b = new Button { Content = text, Tag = text, Style = (Style)FindResource("Pill"), Margin = new Thickness(0, 0, 8, 8) };
            b.Click += (_, _) =>
            {
                var typed = AutoEdName.Text;
                var id = _autoDraft.Id;
                _autoDraft = make();
                _autoDraft.Id = id;
                _autoDraft.Template = null;
                AutoEdName.Text = string.IsNullOrWhiteSpace(typed) || AutoCatalog.Templates.Any(t => Loc.T(t.Name) == typed) || typed == Loc.T("My automation") ? AutoName(_autoDraft) : typed;
                _autoFromChosen = text;
                _autoFromOpen = false;
                _autoChainSaveTried = false;
                FillAutoEditor();
                ShowAutoFrom();
                // the pill is gone with the block: the keyboard goes on to When
                if (b.IsKeyboardFocused) Dispatcher.BeginInvoke(() => AutoEdTrigger.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            AutoEdFrom.Children.Add(b);
        }
        Add(Loc.T("Start from scratch"), () => new AutoSetup { Trigger = AutoTrigger.Cs2Opened, Conditions = new(), Steps = [new() { Action = AutoCatalog.Notify }] });
        foreach (var t in AutoCatalog.Templates)
            Add(Loc.T(t.Name), () => { var s = Spelled(new AutoSetup { Template = t.Id }); s.Name = Loc.T(t.Name); return s; });
        foreach (var x in AutoCatalog.Ideas)
            Add(Loc.T(x.Name), () => { var s = CloneAuto(x); s.Name = Loc.T(x.Name); return s; });
    }

    /// <summary>The editor from the draft: When and its values, Only if's chips, Do's steps, the limit and what it will ask.</summary>
    void FillAutoEditor()
    {
        if (_autoDraft is not { } d) return;
        _autoFilling = true;
        try
        {
            AutoEdTrigger.ItemsSource = AutoTriggerChoices;
            AutoEdTrigger.SelectedValue = d.Trigger ?? AutoTrigger.Cs2Opened;
            var trig = d.Trigger ?? AutoTrigger.Cs2Opened;
            // the phone's ping, or the server's own (its ping through the phone, with the answers lost beside it)
            AutoEdPing.Visibility = trig is AutoTrigger.LinkSample or AutoTrigger.ServerLag ? Visibility.Visible : Visibility.Collapsed;
            AutoEdPingMs.ItemsSource = new[] { 60, 80, 100, 150, 200 }.Select(v => new Choice<int>(v, Loc.F("{0} ms", v))).ToList();
            AutoEdPingMs.SelectedValue = new[] { 60, 80, 100, 150, 200 }.OrderBy(v => Math.Abs(v - d.PingMs)).First();
            AutoEdPingFor.ItemsSource = new[] { 60, 120, 180, 300, 600 }.Select(v => new Choice<int>(v, Fmt.Left(TimeSpan.FromSeconds(v)))).ToList();
            AutoEdPingFor.SelectedValue = new[] { 60, 120, 180, 300, 600 }.OrderBy(v => Math.Abs(v - d.ForSeconds)).First();
            // how often the server you are on is asked: its own, or the pace it had before (5 s, 30 s for few players)
            AutoEdAsk.Visibility = AutoCatalog.FromServer(trig) ? Visibility.Visible : Visibility.Collapsed;
            AutoEdAskEvery.ItemsSource = AskChoices.Select(v => new Choice<int>(v, Loc.F("{0} s", v))).ToList();
            AutoEdAskEvery.SelectedValue = AskChoices.OrderBy(v => Math.Abs(v - AskEveryOf(d, trig).TotalSeconds)).First();
            // which kicks count is a box of choices now (FillAutoServer), the "Also when it only kicks me" tick among them
            AutoEdAnyKick.Visibility = Visibility.Collapsed;
            AutoEdAnyKick.IsChecked = d.AnyKick;
            AutoEdCloses.Visibility = trig == AutoTrigger.Cs2Closed ? Visibility.Visible : Visibility.Collapsed;
            AutoEdCloses.ItemsSource = new[] { new Choice<CloseKind>(CloseKind.Any, Loc.T("either way")), new(CloseKind.Normal, Loc.T("with no error")), new(CloseKind.Crash, Loc.T("with an error (a crash)")) };
            AutoEdCloses.SelectedValue = d.Closes ?? CloseKind.Any;
            AutoEdPerHour.ItemsSource = new[] { 1, 2, 3, 6, 10, 20 }.Select(v => new Choice<int>(v, v.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
            AutoEdPerHour.SelectedValue = new[] { 1, 2, 3, 6, 10, 20 }.OrderBy(v => Math.Abs(v - (d.PerHour ?? 6))).First();
        }
        finally { _autoFilling = false; }
        FillAutoServer(d);
        FillAutoConds();
        FillAutoSteps();
        var t = AutoCatalog.Of(CloneAuto(d).Clamp());
        AutoEdAsks.Visibility = t?.Level >= AutoLevel.MovesServer ? Visibility.Visible : Visibility.Collapsed;
        AutoEdAskEach.Visibility = AutoEdAsks.Visibility;
        AutoEdAskEach.IsChecked = d.AskEachTime;
        AutoEdHidden.Text = AutoCatalog.HiddenNote;
        AutoEdHiddenBox.Visibility = AutoCatalog.NeedsWindow(t) ? Visibility.Visible : Visibility.Collapsed;
        // yours run in the order of the list: the draft's place is its own (a new one goes last)
        var order = AutoSetups.Where(s => s != null).ToList();
        var mine = order.FindIndex(s => s.Key == d.Key);
        var clash = PresetClash(d, mine < 0 ? order.Count : mine, AutoName(d),
            order.Select((s, i) => (s, i)).Where(x => ClashCounts(x.s, d.Key)).Select(x => (AutoName(x.s), AutoCatalog.Of(x.s), x.i, x.s.WaitMinutes)),
            RegionPresets.OnStart(_s.RegionPresets, _s.RegionPresetOnStart) != null ? Loc.T(BuiltinName("startpreset")) : null);
        AutoEdClash.Text = clash ?? "";
        AutoEdClashBox.Visibility = clash == null ? Visibility.Collapsed : Visibility.Visible;
        Dispatcher.BeginInvoke(PinAutoFoot, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ---- Name and Save stay on screen

    void AutoScroll_ScrollChanged(object sender, ScrollChangedEventArgs e) => PinAutoFoot();

    /// <summary>The editor's last line (Name, Save) moved up to the bottom of the page when the editor goes past it.</summary>
    void PinAutoFoot()
    {
        if (AutoEdFoot.RenderTransform is not TranslateTransform shift || shift.IsFrozen) AutoEdFoot.RenderTransform = shift = new TranslateTransform();
        if (_autoDraft == null || !AutoEdFoot.IsVisible || !AutoScroll.IsVisible) { shift.Y = 0; return; }
        var top = AutoEdFoot.TranslatePoint(new Point(0, 0), AutoScroll).Y - shift.Y;
        var frameTop = AutoEdFrameBox.TranslatePoint(new Point(0, 0), AutoScroll).Y;
        shift.Y = -FootShift(top, AutoEdFoot.ActualHeight, AutoScroll.ViewportHeight, frameTop);
    }

    /// <summary>
    /// How far the editor's last line moves up to stay at the bottom of the page: by what of it is below the page, never above the
    /// editor's own top (with the editor scrolled away, it goes with it). 0: it is on screen where it is.
    /// </summary>
    public static double FootShift(double top, double height, double viewport, double frameTop)
    {
        var below = top + height - viewport;
        if (below <= 0) return 0;
        return Math.Max(0, Math.Min(below, top - Math.Max(frameTop, 0) - 48));
    }

    /// <summary>
    /// Another of yours that would change the preset with the draft: on and not stopped after failures in a row (a paused one is held
    /// and doesn't run, so its preset never stays).
    /// </summary>
    public static bool ClashCounts(AutoSetup s, string draftKey) => s.On && !s.Paused && s.Key != draftKey;

    /// <summary>
    /// Others that change the region preset at the same moment (the same trigger), and which preset stays: yours run in the order of
    /// the list, so the lowest one's. When CS2 opens, Regions' preset is applied too, and which of the two comes last isn't fixed:
    /// the editor says so and how to avoid it. Null: none. Each other's WaitMinutes is the length of its Wait steps with no minutes of
    /// their own, as the draft's is.
    /// </summary>
    public static string PresetClash(AutoSetup d, int draftOrder, string draftName, IEnumerable<(string Name, AutoTemplate T, int Order, int WaitMinutes)> others, string startPreset)
    {
        if (d.Steps?.Any(x => x?.Action == AutoCatalog.Preset) != true) return null;
        var same = others.Where(o => o.T != null && o.T.Trigger == d.Trigger && o.T.Steps.Any(x => x.Action == AutoCatalog.Preset)).ToList();
        var says = new List<string>();
        if (same.Count > 0)
        {
            var all = same.Select(o => (o.Name, o.Order, Wait: PresetWait(o.T, o.WaitMinutes))).Append((Name: draftName, Order: draftOrder, Wait: PresetWait(AutoCatalog.Of(d), d.WaitMinutes))).ToList();
            var names = string.Join(", ", same.Select(o => o.Name));
            // one that waits for the match to end applies its preset then, or right away when there's no match: next to one that doesn't,
            // the last can vary (all of them waiting go on in the list's order)
            if (all.Any(o => o.Wait == null) && all.Any(o => o.Wait != null))
                says.Add(Loc.F("{0} also changes the region preset at the same moment. One of them waits for the match to end, so which preset stays can vary: pick the same preset in both, or turn one off.", names));
            // one that waits first (a Wait step) lets the next ones run meanwhile, so the longest wait applies its preset last
            else if (all.Max(o => o.Wait ?? 0) > 0)
            {
                var last = all.OrderBy(o => o.Wait).ThenBy(o => o.Order).Last().Name;
                says.Add(Loc.F("{0} also changes the region preset at the same moment. {1} waits longest before its preset, so its preset stays.", names, last));
            }
            else
            {
                var last = all.MaxBy(o => o.Order).Name;
                says.Add(Loc.F("{0} also changes the region preset at the same moment. Yours run in the order of this list, so the preset of {1} stays.", names, last));
            }
        }
        if (d.Trigger == AutoTrigger.Cs2Opened && startPreset != null)
            says.Add(Loc.F("{0} (Regions) changes it when CS2 opens too, and which one comes last can vary: turn one off, or pick the same preset in both.", startPreset));
        return says.Count == 0 ? null : string.Join(" ", says);
    }

    /// <summary>
    /// How long an automation waits before its last region preset: the minutes of its Wait steps before it (<paramref name="wait"/> for a
    /// Wait with no minutes of its own). Null: that preset waits for the match to end.
    /// </summary>
    public static int? PresetWait(AutoTemplate t, int wait)
    {
        if (t == null) return 0;
        var at = Array.FindLastIndex(t.Steps, x => x.Action == AutoCatalog.Preset);
        if (at < 0) return 0;
        if (t.Steps[at].AfterMatch) return null;
        return t.Steps.Take(at).Where(x => x.Action == AutoCatalog.Wait).Sum(x => x.Minutes ?? wait);
    }

    /// <summary>"Check the server every": the seconds it offers.</summary>
    public static readonly int[] AskChoices = [1, 2, 3, 5, 10, 15, 30, 60];

    /// <summary>A pick in a box: its value and the words shown.</summary>
    public sealed record Choice<T>(T Value, string Text)
    {
        public override string ToString() => Text;
    }

    static List<Choice<AutoTrigger>> AutoTriggerChoices =>
    [
        new(AutoTrigger.Cs2Opened, Loc.T("CS2 opens")),
        new(AutoTrigger.Cs2Closed, Loc.T("CS2 closes")),
        new(AutoTrigger.MatchStarted, Loc.T("A match starts")),
        new(AutoTrigger.MatchEnded, Loc.T("A match ends")),
        // which kicks count is picked next to it: a ban or a VPN block, any kick, a kick for being AFK, a full server
        new(AutoTrigger.Kicked, Loc.T("A server kicks or blocks me")),
        new(AutoTrigger.LinkSample, Loc.T("The phone's ping is high")),
        new(AutoTrigger.PlayerJoined, Loc.T("A player I flagged joins my server")),
        new(AutoTrigger.FewPlayers, Loc.T("My server has few players")),
        new(AutoTrigger.MapLoaded, Loc.T("A map loads on my server")),
        // only the servers of your list are watched for them
        new(AutoTrigger.FollowedSeen, Loc.T("A player I follow is on one of my servers")),
        new(AutoTrigger.ConnectionLost, Loc.T("I lose the connection to my server")),
        new(AutoTrigger.ServerLag, Loc.T("My server lags")),
        new(AutoTrigger.SlotOpened, Loc.T("A full server I watch has a slot")),
    ];

    void AutoEdWhen_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_autoFilling || _autoDraft is not { } d) return;
        if (AutoEdTrigger.SelectedValue is AutoTrigger t && t != d.Trigger)
        {
            d.Trigger = t;
            // a condition that belongs to another trigger goes (the server of a kick, the games of Idle)
            if (t != AutoTrigger.Kicked) d.Conditions?.Remove(AutoCatalog.ServerInList);
            d.Closes = t == AutoTrigger.Cs2Closed ? d.Closes ?? CloseKind.Any : null;
        }
        if (AutoEdPingMs.SelectedValue is int ms) d.PingMs = ms;
        if (AutoEdPingFor.SelectedValue is int sec) d.ForSeconds = sec;
        // only a pick of yours is saved: untouched, it keeps the pace it had before (and follows a data update)
        if (ReferenceEquals(sender, AutoEdAskEvery) && AutoEdAskEvery.SelectedValue is int ask) d.AskSeconds = ask;
        if (AutoEdCloses.SelectedValue is CloseKind k && d.Trigger == AutoTrigger.Cs2Closed) d.Closes = k;
        if (AutoEdPerHour.SelectedValue is int h) d.PerHour = h;
        FillAutoEditor();
    }

    void AutoEdAnyKick_Click(object sender, RoutedEventArgs e)
    {
        if (_autoDraft is { } d) d.AnyKick = AutoEdAnyKick.IsChecked == true;
    }

    /// <summary>Ask me each time: every run that changes the IP or the account asks on screen first (saved with the rest on Save).</summary>
    void AutoEdAskEach_Click(object sender, RoutedEventArgs e)
    {
        if (_autoDraft is { } d) d.AskEachTime = AutoEdAskEach.IsChecked == true;
    }

    // ---- Only if

    void FillAutoConds()
    {
        AutoEdConds.Children.Clear();
        var d = _autoDraft;
        d.Conditions ??= new();
        for (var i = 0; i < d.Conditions.Count; i++) AutoEdConds.Children.Add(CondChip(i));
        if (d.Conditions.Count < AutoSetup.MaxConditions)
        {
            var add = new Button { Style = (Style)FindResource("LinkBtn"), Foreground = Ui.Accent, Content = "+ " + Loc.T("Add a condition"), Margin = new Thickness(0, 0, 0, 6) };
            add.Click += AutoEdAddCond_Click;
            AutoEdConds.Children.Add(add);
        }
    }

    /// <summary>A condition as a chip: its words (with boxes for its values: the hours, the days, the account) and an X that takes it out.</summary>
    FrameworkElement CondChip(int i)
    {
        var c = _autoDraft.Conditions[i];
        var inner = new StackPanel { Orientation = Orientation.Horizontal };
        TextBlock Word(string t) => new() { Text = t, FontSize = 12.5, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        if (AutoCatalog.TimeRange(c) is { } r)
        {
            var hours = Enumerable.Range(0, 48).Select(m => new Choice<int>(m * 30, $"{m / 2:00}:{m % 2 * 30:00}")).ToList();
            // each box says which hour it is to a screen reader ("From", "To"), not only the words beside it
            ComboBox Box(int v, string name, Action<int> set)
            {
                var b = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 84, ItemsSource = hours, SelectedValuePath = "Value", SelectedValue = v / 30 * 30, Margin = new Thickness(0, 2, 6, 2) };
                System.Windows.Automation.AutomationProperties.SetName(b, name);
                b.SelectionChanged += (_, _) => { if (b.SelectedValue is int x) { set(x); } };
                return b;
            }
            inner.ToolTip = Loc.T("Past midnight counts as the day it started: Friday 20:00 to 02:00 includes the night into Saturday.");
            inner.Children.Add(Word(Loc.T("From")));
            inner.Children.Add(Box(r.From, Loc.In("From::time"), x => _autoDraft.Conditions[i] = AutoCatalog.TimeCondition(x, AutoCatalog.TimeRange(_autoDraft.Conditions[i])?.To ?? x)));
            inner.Children.Add(Word(Loc.T("to")));
            inner.Children.Add(Box(r.To, Loc.In("To::time"), x => _autoDraft.Conditions[i] = AutoCatalog.TimeCondition(AutoCatalog.TimeRange(_autoDraft.Conditions[i])?.From ?? x, x)));
        }
        else if (AutoCatalog.Days(c) is { } days)
        {
            inner.Children.Add(Word(Loc.T("On")));
            foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
            {
                var box = new CheckBox { Style = (Style)FindResource("Check"), Content = Loc.Culture.DateTimeFormat.GetAbbreviatedDayName(day), IsChecked = days.Contains(day), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                box.Click += (_, _) =>
                {
                    var now = AutoCatalog.Days(_autoDraft.Conditions[i]) ?? new();
                    if (box.IsChecked == true) now.Add(day); else now.Remove(day);
                    // no day at all would never run: take the chip out instead (the tick coming back says why)
                    if (now.Count == 0) { box.IsChecked = true; Mark(box, "Keep one day at least", ok: false); return; }
                    _autoDraft.Conditions[i] = AutoCatalog.DaysCondition(now);
                };
                inner.Children.Add(box);
            }
        }
        else if (c.StartsWith(AutoCatalog.AccountOf, StringComparison.Ordinal))
        {
            inner.Children.Add(Word(Loc.T("Steam is on")));
            var accounts = _accounts.Select(a => new Choice<string>(a.SteamId, a.Name)).ToList();
            var id = c[AutoCatalog.AccountOf.Length..];
            if (accounts.All(a => a.Value != id)) accounts.Insert(0, new(id, Loc.T("an account that isn't saved any more")));
            var b = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 180, ItemsSource = accounts, SelectedValuePath = "Value", SelectedValue = id, Margin = new Thickness(0, 2, 6, 2) };
            b.SelectionChanged += (_, _) => { if (b.SelectedValue is string v) _autoDraft.Conditions[i] = AutoCatalog.AccountOf + v; };
            inner.Children.Add(b);
        }
        else if (AutoCatalog.ServerCond(c) is { } k)
        {
            switch (k.Kind)
            {
                case AutoCatalog.PlayersMin or AutoCatalog.PlayersMax or AutoCatalog.SlotsMin:
                {
                    var slots = k.Kind == AutoCatalog.SlotsMin;
                    inner.Children.Add(Word(k.Kind == AutoCatalog.PlayersMin ? Loc.T("The server has at least") : k.Kind == AutoCatalog.PlayersMax ? Loc.T("The server has at most") : Loc.T("The server has at least")));
                    var counts = (slots ? new[] { 1, 2, 3, 4, 5 } : new[] { 0, 1, 2, 4, 6, 8, 10, 12, 16, 20, 24, 32 }).Select(v => new Choice<int>(v, v.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
                    var b = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 64, ItemsSource = counts, SelectedValuePath = "Value", Margin = new Thickness(0, 2, 6, 2) };
                    b.SelectedValue = counts.OrderBy(x => Math.Abs(x.Value - k.Number)).First().Value;
                    System.Windows.Automation.AutomationProperties.SetName(b, slots ? Loc.T("At least this many free slots") : Loc.T("How many players"));
                    // "1 free slot", "2 free slots": the word follows the number picked
                    string After(int v) => NoCount(v, slots ? Fmt.Count(v, "free slot", "free slots") : Fmt.Count(v, "player", "players"));
                    var word = Word(After((int)b.SelectedValue));
                    b.SelectionChanged += (_, _) => { if (b.SelectedValue is int v) { _autoDraft.Conditions[i] = AutoCatalog.PlayersCond(k.Kind, v); word.Text = After(v); } };
                    inner.Children.Add(b);
                    inner.Children.Add(word);
                    break;
                }
                case AutoCatalog.MapIs or AutoCatalog.MapNot:
                {
                    // the maps as CS2's console writes them, comma between them (de_mirage, cs_office): one that doesn't read is said, not kept
                    inner.Children.Add(Word(k.Kind == AutoCatalog.MapIs ? Loc.T("The map is") : Loc.T("The map isn't")));
                    var box = new TextBox { Style = (Style)FindResource("FieldBox"), Width = 220, Text = string.Join(", ", k.Maps), Margin = new Thickness(0, 2, 6, 2), VerticalContentAlignment = VerticalAlignment.Center,
                        ToolTip = Loc.T("Map names as CS2 writes them, with a comma between them: de_mirage, de_inferno. A * stands for any letters: de_*. A Workshop map by its name: surf_mesa.") };
                    System.Windows.Automation.AutomationProperties.SetName(box, Loc.T("Maps"));
                    box.LostFocus += (_, _) =>
                    {
                        var next = AutoCatalog.MapsCond(k.Kind, box.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                        if (AutoCatalog.ServerCond(next) == null) { box.Text = string.Join(", ", AutoCatalog.ServerCond(_autoDraft.Conditions[i])?.Maps ?? []); Mark(box, "Write a map as CS2 does, like de_mirage", ok: false); return; }
                        _autoDraft.Conditions[i] = next;
                        box.Text = string.Join(", ", AutoCatalog.ServerCond(next).Maps);
                    };
                    inner.Children.Add(box);
                    break;
                }
                default:
                {
                    inner.Children.Add(Word(k.Kind == AutoCatalog.FlagOn ? Loc.T("A player I flagged is on the server") : Loc.T("No player I flagged is on the server")));
                    var labels = _flags.Select(f => f.Label).Concat(k.Labels).Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList();
                    foreach (var label in labels)
                    {
                        var box = new CheckBox { Style = (Style)FindResource("Check"), Content = label, IsChecked = k.Labels.Contains(label, StringComparer.OrdinalIgnoreCase), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                            ToolTip = Loc.T("None ticked: any flag.") };
                        box.Click += (_, _) =>
                        {
                            var now = (AutoCatalog.ServerCond(_autoDraft.Conditions[i])?.Labels ?? []).ToList();
                            if (box.IsChecked == true) now.Add(label); else now.RemoveAll(x => string.Equals(x, label, StringComparison.OrdinalIgnoreCase));
                            _autoDraft.Conditions[i] = AutoCatalog.FlagCond(k.Kind, now);
                        };
                        inner.Children.Add(box);
                    }
                    break;
                }
            }
        }
        else inner.Children.Add(Word(Cap(AutoCatalog.CondText(c) ?? c)));
        var x = new Button { Style = (Style)FindResource("LinkBtn"), Width = 24, Height = 24, MinHeight = 24, Padding = new Thickness(0), ToolTip = Loc.T("Take it out"), Content = new TextBlock { Text = "\uE711", Style = (Style)FindResource("Icon"), FontSize = 9 } };
        System.Windows.Automation.AutomationProperties.SetName(x, Loc.T("Take it out"));
        x.Click += (_, _) => { _autoDraft.Conditions.RemoveAt(i); FillAutoEditor(); };
        inner.Children.Add(x);
        return new Border
        {
            Child = inner, Background = (Brush)FindResource("Lift"), BorderBrush = Ui.LineStrong, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10, 0, 2, 0), MinHeight = 28, Margin = new Thickness(0, 0, 8, 6), VerticalAlignment = VerticalAlignment.Center,
        };
    }

    /// <summary>
    /// "1 free slot" without its number, for the word after a box that holds the number: <paramref name="counted"/> is what
    /// <see cref="Fmt.Count"/> wrote for <paramref name="n"/> (the right form in each language, never "1 free slots").
    /// </summary>
    public static string NoCount(int n, string counted)
    {
        var head = n.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ";
        return counted != null && counted.StartsWith(head, StringComparison.Ordinal) ? counted[head.Length..] : counted;
    }

    /// <summary>The first letter up, in the app's language (text for the screen).</summary>
    static string Cap(string s) => string.IsNullOrEmpty(s) ? s : s[..1].ToUpper(Loc.Culture) + s[1..];

    void AutoEdAddCond_Click(object sender, RoutedEventArgs e)
    {
        var d = _autoDraft;
        if (d == null) return;
        var lines = new List<object>();
        void Line(string text, string cond, bool show = true)
        {
            if (!show || d.Conditions.Any(c => c == cond || cond.EndsWith(':') && c.StartsWith(cond, StringComparison.Ordinal))) return;
            lines.Add(new MenuLine { Text = text, Pick = () => { d.Conditions.Add(cond); FillAutoEditor(); } });
        }
        Line(Loc.T("Time of day"), AutoCatalog.TimeCondition(20 * 60, 2 * 60), !d.Conditions.Any(c => c.StartsWith(AutoCatalog.TimeOf, StringComparison.Ordinal)));
        Line(Loc.T("Days of the week"), AutoCatalog.DaysCondition([DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday]), !d.Conditions.Any(c => c.StartsWith(AutoCatalog.DaysOf, StringComparison.Ordinal)));
        var active = ActiveAccount() ?? _accounts.FirstOrDefault();
        Line(Loc.T("Steam is on an account"), AutoCatalog.AccountOf + active?.SteamId, active?.SteamId != null && !d.Conditions.Any(c => c.StartsWith(AutoCatalog.AccountOf, StringComparison.Ordinal)));
        Line(Loc.T("The server is in my list"), AutoCatalog.ServerInList, d.Trigger == AutoTrigger.Kicked);
        Line(Loc.T("CS2 is open"), AutoCatalog.Cs2Open, !d.Conditions.Contains(AutoCatalog.Cs2Closed));
        Line(Loc.T("CS2 is closed"), AutoCatalog.Cs2Closed, !d.Conditions.Contains(AutoCatalog.Cs2Open));
        // the server's own: one of each kind, read from its last answer
        bool None(params string[] kinds) => !d.Conditions.Any(c => kinds.Any(k => c.StartsWith(k, StringComparison.Ordinal)));
        Line(Loc.T("The server has at least … players"), AutoCatalog.PlayersCond(AutoCatalog.PlayersMin, 4), None(AutoCatalog.PlayersMin));
        Line(Loc.T("The server has at most … players"), AutoCatalog.PlayersCond(AutoCatalog.PlayersMax, 10), None(AutoCatalog.PlayersMax));
        Line(Loc.T("The server has free slots"), AutoCatalog.PlayersCond(AutoCatalog.SlotsMin, 1), None(AutoCatalog.SlotsMin));
        // a Workshop map by its own name ("workshop/123/surf_mesa" is surf_mesa)
        var map = AutoCatalog.MapBase(_consoleMap) ?? "de_mirage";
        Line(Loc.T("The map is …"), AutoCatalog.MapsCond(AutoCatalog.MapIs, [map]), None(AutoCatalog.MapIs, AutoCatalog.MapNot));
        Line(Loc.T("The map isn't …"), AutoCatalog.MapsCond(AutoCatalog.MapNot, [map]), None(AutoCatalog.MapIs, AutoCatalog.MapNot));
        Line(Loc.T("A player I flagged is on the server"), AutoCatalog.FlagCond(AutoCatalog.FlagOn, []), None(AutoCatalog.FlagOn));
        Line(Loc.T("No player I flagged is on the server"), AutoCatalog.FlagCond(AutoCatalog.FlagOff, []), None(AutoCatalog.FlagOff));
        if (lines.Count > 0) ListMenu(sender as UIElement, lines).IsOpen = true;
    }

    // ---- Do

    /// <summary>
    /// The actions in the step's box, by what they do to you: tell, change something that can be undone, cut the connection. The ones
    /// that move you or cut the connection ask once, when it is saved or turned on: the editor's warning line says it, not each name.
    /// </summary>
    static List<Choice<string>> AutoActionChoices() =>
    [
        new(AutoCatalog.Notify, Loc.T("Warn me")),
        new(AutoCatalog.Wait, Loc.T("Wait")),
        new(AutoCatalog.Preset, Loc.T("Use a region preset")),
        new(AutoCatalog.Idle, Loc.T("Start Idle")),
        new(AutoCatalog.IdleStop, Loc.T("Stop Idle")),
        new(AutoCatalog.WaitGone, Loc.T("Wait for them to leave")),
        new(AutoCatalog.NextServer, Loc.T("Next server of a chain")),
        new(AutoCatalog.CloseCs2, Loc.T("Close CS2")),
        new(AutoCatalog.Rejoin, Loc.T("Join that server")),
        new(AutoCatalog.WaitSlot, Loc.T("Wait for a free slot and join")),
        new(AutoCatalog.ChangeIp, Loc.T("Change IP")),
        new(AutoCatalog.ChangeIpRejoin, Loc.T("Change IP & rejoin")),
        new(AutoCatalog.NextAccount, Loc.T("Next account")),
    ];

    /// <summary>
    /// The line before a step that runs only when the one before it found nothing to do (the "or else"): after the next server of a
    /// chain, "If no server fits:"; after waiting for a slot, "If no slot opens:". Null: it runs after the one before, as always. When
    /// the chain finds a server (or a slot opens) the run ends there (AutoDone.Finish).
    /// </summary>
    public static string ElseLine(string before) => before switch
    {
        AutoCatalog.NextServer => Loc.T("If no server fits:"),
        AutoCatalog.WaitSlot => Loc.T("If no slot opens:"),
        _ => null,
    };

    void FillAutoSteps()
    {
        AutoEdSteps.Children.Clear();
        var d = _autoDraft;
        d.Steps ??= new();
        for (var i = 0; i < d.Steps.Count; i++)
        {
            if (i > 0 && ElseLine(d.Steps[i - 1]?.Action) is { } line)
                AutoEdSteps.Children.Add(new TextBlock { Text = line, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ui.Muted, Margin = new Thickness(18, 2, 0, 6) });
            AutoEdSteps.Children.Add(StepRow(i));
        }
        AutoEdAddStep.Visibility = d.Steps.Count < AutoSetup.MaxSteps ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// After a step's box or its up, down or X redrew the steps, the keyboard goes back to the same control at the same place (the
    /// step now there); one that can't take it (up on the first step) gives it to that step's box.
    /// </summary>
    void RefocusStep(int at, string what)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var n = _autoDraft?.Steps?.Count ?? 0;
            if (n == 0) return;
            var i = Math.Clamp(at, 0, n - 1);
            var all = AllInside<Control>(AutoEdSteps).ToList();
            var c = all.FirstOrDefault(x => x.Tag as string == $"step-{what}-{i}" && x.IsEnabled) ?? all.FirstOrDefault(x => x.Tag as string == $"step-action-{i}");
            c?.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    FrameworkElement StepRow(int i)
    {
        var d = _autoDraft;
        var step = d.Steps[i];
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = false };
        var num = new TextBlock { Text = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), Width = 18, FontFamily = (FontFamily)FindResource("Mono"), FontSize = 12, Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(num);

        Button Sq(string glyph, string what, string tip, bool enabled, Action click)
        {
            var b = new Button { Style = (Style)FindResource("LinkBtn"), Width = 28, Padding = new Thickness(0), ToolTip = tip, IsEnabled = enabled, Tag = $"step-{what}-{i}",
                Content = new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = 10 } };
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            b.Click += (_, _) => { click(); FillAutoEditor(); RefocusStep(i, what); };
            DockPanel.SetDock(b, Dock.Right);
            return b;
        }
        row.Children.Add(Sq("\uE711", "x", Loc.F("Take out step {0}", i + 1), d.Steps.Count > 1, () => d.Steps.RemoveAt(i)));
        row.Children.Add(Sq("\uE74B", "down", Loc.F("Move step {0} down", i + 1), i < d.Steps.Count - 1, () => (d.Steps[i], d.Steps[i + 1]) = (d.Steps[i + 1], d.Steps[i])));
        row.Children.Add(Sq("\uE74A", "up", Loc.F("Move step {0} up", i + 1), i > 0, () => (d.Steps[i], d.Steps[i - 1]) = (d.Steps[i - 1], d.Steps[i])));

        // 280 wide: "Wait for a free slot and join" and the longer languages fit
        var action = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 280, ItemsSource = AutoActionChoices(), SelectedValuePath = "Value", SelectedValue = step.Action, VerticalAlignment = VerticalAlignment.Center,
            Tag = $"step-action-{i}" };
        System.Windows.Automation.AutomationProperties.SetName(action, Loc.F("Step {0}", i + 1));
        action.SelectionChanged += (_, _) =>
        {
            if (action.SelectedValue is not string a || a == step.Action) return;
            d.Steps[i] = NewStep(a);
            // the arrows on a closed box change it at each press: the new box takes the keyboard where the old one had it
            var had = action.IsKeyboardFocusWithin;
            FillAutoEditor();
            if (had) RefocusStep(i, "action");
        };
        row.Children.Add(action);

        switch (step.Action)
        {
            case AutoCatalog.Preset:
            {
                var presets = (_cs2Regions?.Settings.RegionPresets ?? _s.RegionPresets).Where(p => p != null).Select(p => new Choice<Guid>(p.Id, p.Name)).ToList();
                if (presets.Count == 0) { row.Children.Add(Hint(Loc.T("Make a preset on Regions first"))); break; }
                var b = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 180, ItemsSource = presets, SelectedValuePath = "Value", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                b.SelectedValue = presets.FirstOrDefault(p => p.Value == step.Preset)?.Value ?? presets[0].Value;
                step.Preset = (Guid)b.SelectedValue;
                System.Windows.Automation.AutomationProperties.SetName(b, Loc.T("Preset"));
                b.SelectionChanged += (_, _) => { if (b.SelectedValue is Guid g) step.Preset = g; };
                row.Children.Add(b);
                var after = new CheckBox { Style = (Style)FindResource("Check"), Content = Loc.T("after the match"), IsChecked = step.AfterMatch, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = Loc.T("Waits for the match to end (up to 2 h), so a match isn't cut") };
                after.Click += (_, _) => step.AfterMatch = after.IsChecked == true;
                row.Children.Add(after);
                break;
            }
            case AutoCatalog.Wait:
            {
                var mins = new[] { 1, 2, 3, 5, 10, 15, 30 }.Select(v => new Choice<int>(v, Loc.F("{0} min", v))).ToList();
                var b = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 90, ItemsSource = mins, SelectedValuePath = "Value", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                b.SelectedValue = mins.OrderBy(m => Math.Abs(m.Value - (step.Minutes ?? 2))).First().Value;
                step.Minutes = (int)b.SelectedValue;
                System.Windows.Automation.AutomationProperties.SetName(b, Loc.T("How long"));
                b.SelectionChanged += (_, _) => { if (b.SelectedValue is int m) step.Minutes = m; };
                row.Children.Add(b);
                break;
            }
            case AutoCatalog.Idle:
            {
                var n = step.Games?.Count ?? 0;
                var b = new Button { Style = (Style)FindResource("LinkBtn"), Foreground = Ui.Accent, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    Content = n == 0 ? Loc.T("Pick the games in Idle") : AutoCatalog.GamesPicked(n) + " · " + Loc.T("change in Idle"),
                    ToolTip = Loc.T("Opens Idle: tick the games there, then come back here") };
                b.Click += (_, _) => { _autoChoosingStep = i; ShowPage("Idle"); };
                row.Children.Add(b);
                break;
            }
            case AutoCatalog.WaitGone or AutoCatalog.WaitSlot:
            {
                var slot = step.Action == AutoCatalog.WaitSlot;
                var mins = (slot ? new[] { 5, 10, 15, 30, 60 } : new[] { 5, 10, 15, 30, 60, 90, 120 }).Select(v => new Choice<int>(v, Loc.F("up to {0} min", v))).ToList();
                var b = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 130, ItemsSource = mins, SelectedValuePath = "Value", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                b.SelectedValue = mins.OrderBy(m => Math.Abs(m.Value - (step.Minutes ?? (slot ? 10 : 30)))).First().Value;
                step.Minutes = (int)b.SelectedValue;
                System.Windows.Automation.AutomationProperties.SetName(b, Loc.T("How long"));
                b.SelectionChanged += (_, _) => { if (b.SelectedValue is int m) step.Minutes = m; };
                row.Children.Add(b);
                break;
            }
        }
        if (step.Action != AutoCatalog.NextServer) return row;
        var both = new StackPanel();
        both.Children.Add(row);
        both.Children.Add(ChainPanel(step));
        return both;
    }

    // ---- Next server of a chain: the servers in order (from your Servers list), what makes one fit, and chains to start from

    /// <summary>
    /// Under the step: the chain's servers in order (move, take out), "+ Add a server" from your list, the chains the app suggests from
    /// the names in your list (one click fills the chain; you change it after), and what a server needs: players and free slots.
    /// </summary>
    FrameworkElement ChainPanel(AutoStepSetup step)
    {
        step.Chain ??= new();
        // Servers' own refresh runs only on its page: here, servers with no name yet are asked once a minute at most, for their names
        if (_servers.Any(x => string.IsNullOrWhiteSpace(x.ServerName) && x.Answered != false)) _ = AskNamesForChain();
        var panel = new StackPanel { Margin = new Thickness(18, 0, 0, 10) };
        TextBlock Word(string t) => new() { Text = t, FontSize = 12.5, Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        Button Link(string text, string tip, Action click)
        {
            var b = new Button { Style = (Style)FindResource("LinkBtn"), Foreground = Ui.Accent, Content = text, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => { click(); FillAutoEditor(); };
            return b;
        }
        Button Sq(string glyph, string tip, bool enabled, Action click)
        {
            var b = new Button { Style = (Style)FindResource("LinkBtn"), Width = 24, Height = 24, MinHeight = 24, Padding = new Thickness(0), ToolTip = tip, IsEnabled = enabled, Content = new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = 9 } };
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            b.Click += (_, _) => { click(); FillAutoEditor(); };
            return b;
        }

        // the servers, in order
        var chain = step.Chain;
        for (var k = 0; k < chain.Count; k++)
        {
            var at = k;
            var srv = ListServer(chain[k]);
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
            line.Children.Add(new TextBlock { Text = $"{k + 1}.", Width = 22, FontFamily = (FontFamily)FindResource("Mono"), FontSize = 12, Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Center });
            // a server with no name yet says so (its address follows), never the address twice
            line.Children.Add(new TextBlock { Text = srv?.RowTitle ?? chain[k], FontSize = 12.5, Foreground = srv == null ? Ui.Faint : Ui.Text, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 380, TextTrimming = TextTrimming.CharacterEllipsis });
            line.Children.Add(new TextBlock { Text = srv == null ? Loc.T("not in your list any more") : chain[k], FontSize = 11.5, FontFamily = (FontFamily)FindResource("Mono"), Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) });
            line.Children.Add(Sq("", Loc.F("Move server {0} up", k + 1), k > 0, () => (chain[at], chain[at - 1]) = (chain[at - 1], chain[at])));
            line.Children.Add(Sq("", Loc.F("Move server {0} down", k + 1), k < chain.Count - 1, () => (chain[at], chain[at + 1]) = (chain[at + 1], chain[at])));
            line.Children.Add(Sq("", Loc.F("Take out server {0}", k + 1), true, () => chain.RemoveAt(at)));
            panel.Children.Add(line);
        }
        // a chain with no servers can't be saved: its line is a warning, and after a Save that found it, the Save's own words
        if (chain.Count == 0)
        {
            var empty = new DockPanel { Margin = new Thickness(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
            var icon = new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 12, Foreground = Ui.Warn, Margin = new Thickness(0, 2, 8, 0) };
            DockPanel.SetDock(icon, Dock.Left);
            empty.Children.Add(icon);
            empty.Children.Add(new TextBlock { Text = ChainEmptyText(_autoChainSaveTried), FontSize = 12, Foreground = Ui.Warn, TextWrapping = TextWrapping.Wrap, MaxWidth = 720,
                FontWeight = _autoChainSaveTried ? FontWeights.SemiBold : FontWeights.Normal });
            panel.Children.Add(empty);
            if (_autoChainSaveTried) Dispatcher.BeginInvoke(() => empty.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        var adds = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
        // the servers not in the chain yet, by community and number ("Retakes #2" before "#19"), so a long list reads in order (it scrolls past 20)
        var others = ChainMenuOrder(_servers.Where(x => !chain.Contains(x.Key)).Select(x => (x.Key, Name: x.ServerName, x.Label))).Select(ListServer).ToList();
        if (chain.Count < AutoStepSetup.MaxChain && others.Count > 0)
        {
            var add = new Button { Style = (Style)FindResource("LinkBtn"), Foreground = Ui.Accent, Content = "+ " + Loc.T("Add a server"), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            add.Click += (_, _) => ListMenu(add, others.Select(x => (object)new MenuLine { Text = ChainServerText(x.Label, x.ServerName, x.Key), Pick = () => { if (chain.Count < AutoStepSetup.MaxChain && !chain.Contains(x.Key)) chain.Add(x.Key); FillAutoEditor(); } }).ToList()).IsOpen = true;
            adds.Children.Add(add);
        }
        else if (_servers.Count == 0) adds.Children.Add(Word(Loc.T("Add servers on the Servers page first.")));
        // chains from the names in your list: one community and one mode; you check and change them. First, the servers you starred
        var suggested = ServerChains.Suggest(_servers.Select(x => (x.Key, x.ServerName, x.Network))).Take(6).ToList();
        var favorites = FavoriteChain(_servers.Select(x => (x.Key, Name: x.ServerName, x.Label, x.Favorite)));
        if (suggested.Count > 0 || favorites.Count > 0)
        {
            adds.Children.Add(Word(Loc.T("Start from:")));
            if (favorites.Count > 0)
                adds.Children.Add(Link(Loc.T("My favorites (★)"), Loc.T("Puts the servers you starred on Servers in the chain, by community and number. Check them and change what you want."),
                    () => { chain.Clear(); chain.AddRange(favorites); }));
            foreach (var sg in suggested)
                adds.Children.Add(Link(Loc.F("{0} ({1})", sg.Name, sg.Keys.Count), Loc.T("Puts these servers in the chain, in the order of their numbers. Check them and change what you want."),
                    () => { chain.Clear(); chain.AddRange(sg.Keys); }));
        }
        panel.Children.Add(adds);

        // what a server needs to be picked
        var needs = new WrapPanel();
        needs.Children.Add(Word(Loc.T("Pick one with at least")));
        var players = new[] { 0, 1, 2, 4, 6, 8, 10, 15 }.Select(v => new Choice<int>(v, v.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
        var pb = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 64, ItemsSource = players, SelectedValuePath = "Value", Margin = new Thickness(0, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center };
        pb.SelectedValue = players.OrderBy(p => Math.Abs(p.Value - (step.MinPlayers ?? 0))).First().Value;
        step.MinPlayers = (int)pb.SelectedValue;
        System.Windows.Automation.AutomationProperties.SetName(pb, Loc.T("At least this many players"));
        // "1 player and", "1 free slot": the words follow the numbers picked
        var playersWord = Word(NoCount(step.MinPlayers ?? 0, Fmt.Count(step.MinPlayers ?? 0, "player and", "players and")));
        pb.SelectionChanged += (_, _) => { if (pb.SelectedValue is int v) { step.MinPlayers = v; playersWord.Text = NoCount(v, Fmt.Count(v, "player and", "players and")); } };
        needs.Children.Add(pb);
        needs.Children.Add(playersWord);
        var slots = new[] { 1, 2, 3, 4, 5 }.Select(v => new Choice<int>(v, v.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
        var sb = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 64, ItemsSource = slots, SelectedValuePath = "Value", Margin = new Thickness(0, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center };
        sb.SelectedValue = slots.OrderBy(p => Math.Abs(p.Value - (step.MinSlots ?? 1))).First().Value;
        step.MinSlots = (int)sb.SelectedValue;
        System.Windows.Automation.AutomationProperties.SetName(sb, Loc.T("At least this many free slots"));
        var slotsWord = Word(NoCount(step.MinSlots ?? 1, Fmt.Count(step.MinSlots ?? 1, "free slot", "free slots")));
        sb.SelectionChanged += (_, _) => { if (sb.SelectedValue is int v) { step.MinSlots = v; slotsWord.Text = NoCount(v, Fmt.Count(v, "free slot", "free slots")); } };
        needs.Children.Add(sb);
        needs.Children.Add(slotsWord);
        var fullest = new CheckBox { Style = (Style)FindResource("Check"), Content = Loc.T("fullest first"), IsChecked = step.Fullest, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("Off: the first that fits, in the chain's order. On: the one with the most players.") };
        fullest.Click += (_, _) => step.Fullest = fullest.IsChecked == true;
        needs.Children.Add(fullest);
        panel.Children.Add(needs);
        // only servers on these maps (as the map conditions: CS2's names, a comma between them; empty: any map)
        var onMaps = new WrapPanel();
        onMaps.Children.Add(Word(Loc.T("Only on maps")));
        var mb = new TextBox { Style = (Style)FindResource("FieldBox"), Width = 220, Text = string.Join(", ", step.Maps ?? []), Margin = new Thickness(0, 2, 6, 2), VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = Loc.T("Map names as CS2 writes them, with a comma between them: de_mirage, de_inferno. Empty: any map.") };
        System.Windows.Automation.AutomationProperties.SetName(mb, Loc.T("Only on maps"));
        mb.LostFocus += (_, _) =>
        {
            var words = mb.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (words.Any(w => !AutoCatalog.MapName(w.ToLowerInvariant()))) { mb.Text = string.Join(", ", step.Maps ?? []); Mark(mb, "Write a map as CS2 does, like de_mirage", ok: false); return; }
            step.Maps = AutoCatalog.CleanMaps(words);
            mb.Text = string.Join(", ", step.Maps ?? []);
        };
        onMaps.Children.Add(mb);
        panel.Children.Add(onMaps);
        // on the left under the boxes (it was centred: Stretch with a MaxWidth); "If no server fits:" before the next step says the rest
        panel.Children.Add(new TextBlock { Text = ChainSkipsText(_autoDraft?.Trigger),
            FontSize = 12, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap, MaxWidth = 720, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Left });
        return panel;
    }

    /// <summary>
    /// Which servers of the chain are never picked (ServerPick.Next): one that banned this account, the one you are on (for a kick, the
    /// one that kicked you) or left a moment ago. A flagged player there counts only when a flagged player started it (the labels ticked
    /// under When; none ticked: any flag), so only then is it said.
    /// </summary>
    public static string ChainSkipsText(AutoTrigger? trigger) => trigger == AutoTrigger.PlayerJoined
        ? Loc.T("Skips servers that banned this account, the one you are on or just left, and ones with a player of these flags.")
        : Loc.T("Skips servers that banned this account and the one you are on or just left.");

    /// <summary>The line of a chain with no servers: what to do, and after a Save that found it, that it can't be saved so.</summary>
    public static string ChainEmptyText(bool saveTried) => saveTried
        ? Loc.T("Pick the servers of this chain to save: add them from your Servers list, or start from a suggestion.")
        : Loc.T("No servers in the chain yet: add them from your Servers list, or start from a suggestion.");

    /// <summary>"My favorites (★)": the servers you starred on Servers, by community and number as "+ Add a server" lists them, 12 at most.</summary>
    public static List<string> FavoriteChain(IEnumerable<(string Key, string Name, string Label, bool Favorite)> servers) =>
        ChainMenuOrder((servers ?? []).Where(x => x.Favorite && x.Key != null).Select(x => (x.Key, x.Name, x.Label))).Distinct().Take(AutoStepSetup.MaxChain).ToList();

    // ---- When: the server triggers' values

    /// <summary>A flagged player joins: which labels count (none ticked: any flag). Few players: how few, for how long.</summary>
    void FillAutoServer(AutoSetup d)
    {
        AutoEdServer.Children.Clear();
        var trig = d.Trigger ?? AutoTrigger.Cs2Opened;
        AutoEdServer.Visibility = AutoCatalog.FromServer(trig) || trig is AutoTrigger.Kicked or AutoTrigger.MapLoaded or AutoTrigger.FollowedSeen
            or AutoTrigger.ConnectionLost or AutoTrigger.SlotOpened ? Visibility.Visible : Visibility.Collapsed;
        TextBlock Word(string t) => new() { Text = t, Style = (Style)AutoEdServer.FindResource("AutoEdWord") };
        if (trig == AutoTrigger.ConnectionLost)
        {
            AutoEdServer.Children.Add(Hint(Loc.T("When CS2 says the server stopped answering. Never a kick or a ban, nor while the app changes the IP.")));
            return;
        }
        if (trig == AutoTrigger.ServerLag)
        {
            // the answers lost beside the ping: off, or a share of the asks (at Check the server every)
            AutoEdServer.Children.Add(Word(Loc.T("or it loses")));
            var shares = new[] { 0, 5, 10, 20, 30, 50 }.Select(v => new Choice<int>(v, v == 0 ? "—" : $"{v}%")).ToList();
            var lb = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 72, ItemsSource = shares, SelectedValuePath = "Value", VerticalAlignment = VerticalAlignment.Center };
            lb.SelectedValue = d.LossPct is { } lp ? shares.Skip(1).OrderBy(c => Math.Abs(c.Value - lp)).First().Value : 0;
            System.Windows.Automation.AutomationProperties.SetName(lb, Loc.T("Answers lost"));
            lb.SelectionChanged += (_, _) => { if (lb.SelectedValue is int v) d.LossPct = v == 0 ? null : v; };
            AutoEdServer.Children.Add(lb);
            AutoEdServer.Children.Add(Word(Loc.T("of its answers")));
            AutoEdServer.Children.Add(Hint(Loc.T("The server you are on, asked through the phone.")));
            return;
        }
        if (trig == AutoTrigger.SlotOpened)
        {
            // the servers it watches, from your list: ticked ones in the list's order (up to 6)
            d.Servers ??= new();
            var mine = d.Servers;
            foreach (var key in mine.ToList())
            {
                var at = key;
                var srv = ListServer(key);
                var chip = new Button { Style = (Style)FindResource("LinkBtn"), Content = (srv?.RowTitle ?? key) + "  ✕", Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = Loc.T("Take it out") };
                chip.Click += (_, _) => { mine.Remove(at); FillAutoEditor(); };
                AutoEdServer.Children.Add(chip);
            }
            var others = ChainMenuOrder(_servers.Where(x => !mine.Contains(x.Key)).Select(x => (x.Key, Name: x.ServerName, x.Label))).Select(ListServer).ToList();
            if (mine.Count < AutoSetup.MaxWatch && others.Count > 0)
            {
                var add = new Button { Style = (Style)FindResource("LinkBtn"), Foreground = Ui.Accent, Content = "+ " + Loc.T("Add a server"), VerticalAlignment = VerticalAlignment.Center };
                add.Click += (_, _) => ListMenu(add, others.Select(x => (object)new MenuLine { Text = ChainServerText(x.Label, x.ServerName, x.Key), Pick = () => { if (mine.Count < AutoSetup.MaxWatch && !mine.Contains(x.Key)) mine.Add(x.Key); FillAutoEditor(); } }).ToList()).IsOpen = true;
                AutoEdServer.Children.Add(add);
            }
            AutoEdServer.Children.Add(Hint(mine.Count == 0 ? Loc.T("Pick up to 6 servers from your list. Each one is asked every 15 s.")
                : Loc.T("Each one is asked every 15 s; it starts when one goes from full to a free slot.")));
            return;
        }
        if (trig == AutoTrigger.Kicked)
        {
            // which kicks count: a ban or a VPN block (as it was), any kick too (the old tick), only for being AFK, only a full server
            var kinds = new[]
            {
                new Choice<int>(0, Loc.T("a ban or a VPN block")), new(1, Loc.T("any kick, ban or VPN block")),
                new(2, Loc.T("a kick for being AFK")), new(3, Loc.T("the server is full")),
            };
            var k = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 220, ItemsSource = kinds, SelectedValuePath = "Value", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            k.SelectedValue = d.Only switch { KickOnly.Afk => 2, KickOnly.Full => 3, _ => d.AnyKick ? 1 : 0 };
            System.Windows.Automation.AutomationProperties.SetName(k, Loc.T("Which kicks count"));
            k.SelectionChanged += (_, _) =>
            {
                if (k.SelectedValue is not int v) return;
                d.AnyKick = v == 1;
                d.Only = v switch { 2 => KickOnly.Afk, 3 => KickOnly.Full, _ => null };
                FillAutoEditor();
            };
            AutoEdServer.Children.Add(k);
            if (d.Only == KickOnly.Afk) AutoEdServer.Children.Add(Hint(Loc.T("By CS2's own idle code, or the server's reason saying AFK or idle.")));
            return;
        }
        if (trig == AutoTrigger.MapLoaded)
        {
            AutoEdServer.Children.Add(Hint(Loc.T("When you join a community server and at each map change. Pick maps under Only if.")));
            return;
        }
        if (trig is AutoTrigger.PlayerJoined or AutoTrigger.FollowedSeen)
        {
            // the labels of your flags (and the ones it already has), in the order they were made; a player you follow, of the followed ones
            var labels = _flags.Where(f => trig == AutoTrigger.PlayerJoined || f.Follow).Select(f => f.Label).Concat(d.Labels ?? []).Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
            if (labels.Count == 0)
            {
                AutoEdServer.Children.Add(Hint(trig == AutoTrigger.PlayerJoined ? Loc.T("Flag players first: right-click a player on Servers.")
                    : Loc.T("Follow a player first: right-click a player on Servers, then Follow.")));
                return;
            }
            // the trigger already says "flagged": the boxes only say which labels count
            AutoEdServer.Children.Add(Word(Loc.T("Only these labels:")));
            foreach (var label in labels)
            {
                var box = new CheckBox { Style = (Style)FindResource("Check"), Content = label, IsChecked = d.Labels?.Contains(label, StringComparer.OrdinalIgnoreCase) == true, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                box.Click += (_, _) =>
                {
                    var now = d.Labels ?? new();
                    if (box.IsChecked == true) now.Add(label); else now.RemoveAll(x => string.Equals(x, label, StringComparison.OrdinalIgnoreCase));
                    d.Labels = AutoSetup.CleanLabels(now);
                };
                AutoEdServer.Children.Add(box);
            }
            AutoEdServer.Children.Add(Hint(trig == AutoTrigger.PlayerJoined ? Loc.T("None ticked: any flag.") : Loc.T("None ticked: anyone you follow.")));
            return;
        }
        if (trig != AutoTrigger.FewPlayers) return;
        AutoEdServer.Children.Add(Word(Loc.T("fewer than")));
        var counts = new[] { 2, 3, 4, 5, 6, 8, 10 }.Select(v => new Choice<int>(v, v.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
        var n = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 64, ItemsSource = counts, SelectedValuePath = "Value", VerticalAlignment = VerticalAlignment.Center };
        n.SelectedValue = counts.OrderBy(c => Math.Abs(c.Value - d.FewUnder)).First().Value;
        d.FewUnder = (int)n.SelectedValue;
        System.Windows.Automation.AutomationProperties.SetName(n, Loc.T("Fewer than this many players"));
        n.SelectionChanged += (_, _) => { if (n.SelectedValue is int v) d.FewUnder = v; };
        AutoEdServer.Children.Add(n);
        AutoEdServer.Children.Add(Word(Loc.T("players, for")));
        var times = new[] { 60, 120, 180, 300, 600 }.Select(v => new Choice<int>(v, Fmt.Left(TimeSpan.FromSeconds(v)))).ToList();
        var f = new ComboBox { Style = (Style)FindResource("FieldCombo"), Width = 90, ItemsSource = times, SelectedValuePath = "Value", VerticalAlignment = VerticalAlignment.Center };
        f.SelectedValue = times.OrderBy(c => Math.Abs(c.Value - d.ForSeconds)).First().Value;
        d.ForSeconds = (int)f.SelectedValue;
        System.Windows.Automation.AutomationProperties.SetName(f, Loc.T("For how long"));
        f.SelectionChanged += (_, _) => { if (f.SelectedValue is int v) d.ForSeconds = v; };
        AutoEdServer.Children.Add(f);
    }

    static TextBlock Hint(string t) => new() { Text = t, FontSize = 12, Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };

    static AutoStepSetup NewStep(string action) => new()
    {
        Action = action,
        Minutes = action switch { AutoCatalog.Wait => 2, AutoCatalog.WaitGone => 30, AutoCatalog.WaitSlot => 10, _ => null },
        AfterMatch = action == AutoCatalog.Preset,
        Games = action == AutoCatalog.Idle ? new() : null,
        Chain = action == AutoCatalog.NextServer ? new() : null,
        MinPlayers = action == AutoCatalog.NextServer ? 2 : null,
        MinSlots = action == AutoCatalog.NextServer ? 1 : null,
    };

    void AutoEdAddStep_Click(object sender, RoutedEventArgs e)
    {
        if (_autoDraft is not { } d || d.Steps.Count >= AutoSetup.MaxSteps) return;
        d.Steps.Add(NewStep(AutoCatalog.Notify));
        FillAutoEditor();
    }

    /// <summary>Back from Idle with a step waiting for its games: the ticked ones (and the ones running) become the step's.</summary>
    void TakeStepGames()
    {
        if (_autoChoosingStep < 0 || _autoDraft?.Steps is not { } steps || _autoChoosingStep >= steps.Count) { _autoChoosingStep = -1; return; }
        var running = Games?.Sessions?.Where(x => x.AppId != SteamGames.Cs2AppId).Select(x => x.AppId) ?? [];
        var games = running.Concat(_idlePicked).Distinct().Take(32).ToList();
        if (games.Count > 0) steps[_autoChoosingStep].Games = games;
        _autoChoosingStep = -1;
        FillAutoEditor();
    }

    // ---- Save

    async void AutoEdSave_Click(object sender, RoutedEventArgs e)
    {
        if (_autoDraft is not { } d) return;
        var tpl = AutoCatalog.Find(d.Template);
        var typed = AutoEdName.Text?.Trim();
        d.Name = string.IsNullOrEmpty(typed) || tpl != null && typed == Loc.T(tpl.Name) ? (tpl == null ? Loc.T("My automation") : null) : typed;
        d.Clamp();
        if (AutoCatalog.Of(d) is not { } t) { Toast(Loc.T("Add at least one step."), Tone.Warn); return; }
        if (t.Steps.Any(x => x.Action == AutoCatalog.Preset && x.Preset == null)) { Toast(Loc.T("Pick a preset for the step that uses one."), Tone.Warn); return; }
        // said on the chain's own line (in Warn, brought into view), where the servers are picked
        if (ChainMissing(t)) { _autoChainSaveTried = true; FillAutoEditor(); return; }
        // "a full server you watch" with none to watch: the same, said where the servers are picked (+ Add a server under When)
        if (WatchMissing(t, d)) { Toast(Loc.T("Pick the servers it watches first, then turn this on."), Tone.Warn); return; }
        var old = _autoEditKey == null ? null : AutoSetupByKey(_autoEditKey);
        var wasOn = old?.On == true;
        // the yes given before still counts only for the same steps that cut the connection
        var sameCuts = old is { Agreed: true } && AutoCatalog.Of(old) is { } ot && ot.Trigger == t.Trigger
            && ot.Steps.Where(x => x.Level >= AutoLevel.MovesServer).Select(x => x.Action).SequenceEqual(t.Steps.Where(x => x.Level >= AutoLevel.MovesServer).Select(x => x.Action));
        d.Agreed = t.Level >= AutoLevel.MovesServer && sameCuts;
        d.Paused = false;
        d.On = false;
        var offNote = false;
        // New: Save and turn on. One that was on stays on; a step that cuts the connection and is new to it asks again first
        if (_autoEditNew || wasOn)
        {
            if (wasOn && (sameCuts || t.Level < AutoLevel.MovesServer) && !t.Steps.Any(x => x.Action == AutoCatalog.Idle && (x.Games?.Count ?? d.Games.Count) == 0)) d.On = true;
            else offNote = !await TurnOnAuto(d, t);
        }
        var i = old == null ? -1 : AutoSetups.IndexOf(old);
        if (i >= 0) AutoSetups[i] = d; else AutoSetups.Add(d);
        Auto.Reset(d.Key);
        _autoTests.Remove(d.Key);
        SaveSettings();
        Log.Info($"Automation \"{Loc.En(AutoName(d))}\" saved: {string.Concat(AutoCatalog.Describe(t, d, PresetName).Select(x => x.Text))}");
        CloseAutoEditor();
        ShowAutomationsPage();
        if (offNote) Toast(Loc.F("{0} saved, but off: turn it on when you're ready.", AutoName(d)), Tone.Warn);
        else Toast(Loc.F("{0} saved.", AutoName(d)), true);
    }
}

/// <summary>One of yours as its row shows it (MainWindow.xaml, AutoMineRowTpl).</summary>
public sealed class AutoMineRow
{
    public string Key { get; init; }
    public string Name { get; init; }
    public bool On { get; init; }
    public bool Mine { get; init; }
    public string MineText => Loc.T("Custom");
    public string Chip { get; init; }
    public Brush ChipBrush { get; init; }
    public List<(string Text, bool Strong)> Parts { get; init; }
    public string Last { get; init; }
    public Brush LastBrush { get; init; }
    public bool Editing { get; init; }
    public (List<string> Lines, bool? Would)? Test { get; init; }
    public bool TestShown => Test != null;
    public string TestLabel => TestShown ? Loc.T("Hide test") : Loc.T("Test");
    public string TestTip => Loc.T("What it would do now. Nothing changes.");
    public string TestName => Loc.F("Test {0}", Name);
    public string EditLabel => Editing ? Loc.T("Close") : Loc.T("Edit");
    public string EditName => Loc.F("Edit {0}", Name);
    public string MoreTip => Loc.T("More");
    public string MoreName => Loc.F("More for {0}", Name);
    public string SwitchTip => Loc.T("On: it runs by itself when it happens. Off: never.");
    public Thickness RowLine => Editing ? new Thickness(0) : new Thickness(0, 0, 0, 1);
}
