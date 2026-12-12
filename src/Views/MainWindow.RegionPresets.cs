using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SRT.Core;

namespace SRT;

public partial class MainWindow
{
    readonly DateTime _regionPresetWatchSince = DateTime.Now;
    bool _updatingRegionPresets;

    void RefreshRegionPresets(Guid? selected = null)
    {
        _updatingRegionPresets = true;
        try
        {
            var settings = _regionGame.Settings;
            var presets = (settings.RegionPresets ?? new()).Where(p => p != null).ToList();
            AutomationProperties.SetName(RegionPresetPicker, Loc.T(Texts.RegionPresets));
            RegionPresetPicker.ItemsSource = presets;
            RegionPresetPicker.SelectedValue = selected;
            if (RegionPresetPicker.SelectedIndex < 0 && presets.Count > 0) RegionPresetPicker.SelectedIndex = 0;
            RegionPresetStartup.ItemsSource = presets.Prepend(new RegionPreset(Guid.Empty, Loc.T("No preset"), null, null)).ToList();
            RegionPresetStartup.SelectedValue = RegionPresets.OnStart(presets, settings.RegionPresetOnStart)?.Id ?? Guid.Empty;
            RegionPresetStartupLabel.Content = _regionGame == _cs2Regions ? Loc.T(Texts.RegionPresetStart) : Loc.F("Apply when {0} starts", _regionGame.Game.Name);
            RegionPresetStartupHint.Text = _regionGame == _cs2Regions ? Loc.T(Texts.RegionPresetStartHint)
                : Loc.T("Keep the app open. If the game still uses the previous regions, restart it between matches.");
        }
        finally { _updatingRegionPresets = false; }
        UpdateRegionPresetButtons();
    }

    void UpdateRegionPresetButtons()
    {
        if (RegionPresetApply == null || RegionPresetSave == null || RegionPresetRename == null || RegionPresetRemove == null) return;
        var selected = RegionPresetPicker.SelectedItem is RegionPreset;
        // The Preset pill shows the preset picked in its list (it opens the presets)
        RegionPresetsPanel.Tag = (RegionPresetPicker.SelectedItem as RegionPreset)?.Name ?? Loc.T("No preset");
        var hasRegions = _regionInfos is { Count: > 0 };
        RegionPresetApply.IsEnabled = selected && hasRegions;
        RegionPresetSave.IsEnabled = hasRegions;
        RegionPresetRename.IsEnabled = RegionPresetRemove.IsEnabled = selected;
        if (RegionPresetShare != null) RegionPresetShare.IsEnabled = RegionPresetManage.IsEnabled = selected;
    }

    void RegionPresetPicker_Changed(object sender, SelectionChangedEventArgs e) => UpdateRegionPresetButtons();

    void RegionPresetStartup_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingRegionPresets || _regionGame == null || RegionPresetStartup.SelectedValue is not Guid id) return;
        _regionGame.LastObservedStart = _regionGame.PresetSetAt = DateTime.Now;
        _regionGame.PendingPreset = null;
        _regionGame.Settings.RegionPresetOnStart = id == Guid.Empty ? null : id;
        SaveSettings();
    }

    async void RegionPresetSave_Click(object sender, RoutedEventArgs e) => await EditRegionPreset(null);

    /// <summary>Manage: its menu (Rename preset, Remove preset) under the button, in the presets' panel.</summary>
    void RegionPresetManage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.ContextMenu is not ContextMenu m) return;
        m.PlacementTarget = b;
        m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        m.IsOpen = true;
    }

    async void RegionPresetRename_Click(object sender, RoutedEventArgs e)
    {
        if (RegionPresetPicker.SelectedItem is RegionPreset preset) await EditRegionPreset(preset);
    }

    async Task EditRegionPreset(RegionPreset preset)
    {
        var state = _regionGame;
        var settings = state.Settings;
        var id = preset?.Id ?? Guid.NewGuid();
        RegionPresetsPanel.IsExpanded = false;   // the presets' popup closes before the question, not left lit on top of its dimming
        DialogInput.Text = preset?.Name ?? "";
        DialogInput.Tag = "";
        var title = preset == null ? Texts.RegionPresetSave : Texts.RegionPresetRename;
        if (!await Ask(title, Loc.F("Enter a name of up to {0} characters.", RegionPresets.NameLimit), Loc.T("Save"), inputs: 1,
            label1: Loc.T("Preset name"))) return;

        string error;
        var updated = preset == null
            ? RegionPresets.Save(settings.RegionPresets, id, DialogInput.Text, settings.BlockedRegions, settings.RegionsKeep, out error)
            : RegionPresets.Rename(settings.RegionPresets, id, DialogInput.Text, out error);
        if (error != null) { Toast(Loc.T(error), false); return; }
        settings.RegionPresets = updated;
        SaveSettings();
        if (state == _regionGame) RefreshRegionPresets(id);
        // the popup closed before the question: only the pill's label changed, so it is said
        var name = updated.FirstOrDefault(p => p.Id == id)?.Name ?? DialogInput.Text;
        Toast(preset == null ? Loc.F("Preset “{0}” saved.", name) : Loc.F("Preset renamed to “{0}”.", name), true);
    }

    async void RegionPresetRemove_Click(object sender, RoutedEventArgs e)
    {
        var state = _regionGame;
        var settings = state.Settings;
        RegionPresetsPanel.IsExpanded = false;   // the popup closes first, as in EditRegionPreset
        if (RegionPresetPicker.SelectedItem is not RegionPreset preset ||
            !await Ask(Texts.RegionPresetRemove, Loc.F("Remove the saved preset “{0}”?", preset.Name), Loc.T("Remove"), danger: true)) return;
        settings.RegionPresets = RegionPresets.Remove(settings.RegionPresets, preset.Id);
        if (settings.RegionPresetOnStart == preset.Id)
        {
            settings.RegionPresetOnStart = null;
            state.PendingPreset = null;
        }
        SaveSettings();
        if (state == _regionGame) RefreshRegionPresets();
        Toast(Loc.F("Preset “{0}” removed.", preset.Name), true);
    }

    // ------------------------------------------------------------ Share a preset by link, import one (Core/ShareCode.cs)

    /// <summary>Copies the picked preset's link: its name, the game and its regions, nothing else.</summary>
    void RegionPresetShare_Click(object sender, RoutedEventArgs e)
    {
        if (RegionPresetPicker.SelectedItem is not RegionPreset preset || _regionGame == null) return;
        RegionPresetsPanel.IsExpanded = false;
        try
        {
            Clipboard.SetText(ShareCode.PresetMessage(preset, _regionGame.Game));
            Toast(Loc.F("Share link to “{0}” copied. It has the preset's name and regions, nothing else.", preset.Name), true);
        }
        catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
    }

    /// <summary>
    /// Import preset…: the code or link (the clipboard's when it has one), then the review (what it allows and blocks with today's list,
    /// how it differs from now, the name to save it under), then Save preset. Refused before the review: the same regions as a saved
    /// preset, or a preset that would leave no region on. It is saved in its game's presets and never applied: Apply preset is a click.
    /// </summary>
    async void RegionPresetImport_Click(object sender, RoutedEventArgs e)
    {
        RegionPresetsPanel.IsExpanded = false;   // the popup closes before the question, as in EditRegionPreset
        string clip = null;
        try { if (Clipboard.ContainsText() && ShareCode.Has(Clipboard.GetText())) clip = Clipboard.GetText().Trim(); } catch { }
        DialogInput.Text = clip ?? "";
        DialogInput.Tag = Loc.T("Paste the code or the link");
        if (!await Ask(Loc.T("Import preset"), Loc.T("Paste a preset's share code, its link or the whole message. You see what it does before anything is saved."),
            Loc.T("Next"), inputs: 1, label1: Loc.T("Code or link"))) return;
        var read = ShareCode.Read(DialogInput.Text);
        if (!read.Ok) { Toast(read.Error, false); return; }
        if (read.Preset is not { } shared) { Toast(Loc.T("This is a crosshair: add it on the Crosshairs page."), false); return; }
        if (_regionGames.FirstOrDefault(s => s.Game == shared.Game) is not { } state) return;
        var settings = state.Settings;
        if (ShareCode.SameAs(settings.RegionPresets, shared) is { } had) { Toast(Loc.F("You already have this preset as “{0}”.", had.Name), true); return; }
        if (ShareCode.LeavesNothing(shared, state.Infos)) { Toast(Loc.T("This preset leaves no region on with today's list, so it wasn't imported."), false); return; }
        if ((settings.RegionPresets?.Count ?? 0) >= RegionPresets.Limit) { Toast(Loc.T("The preset list is full. Remove a preset to save another."), false); return; }

        DialogInput.Text = ShareCode.FreePresetName(settings.RegionPresets, shared.Name);
        DialogInput.Tag = "";
        if (!await Ask(Loc.T("Review imported preset"), ShareCode.PresetQuestion(shared, state.Infos, settings.BlockedRegions), Loc.T("Save preset"),
            inputs: 1, label1: Loc.T("Preset name"))) return;
        var id = Guid.NewGuid();
        var updated = RegionPresets.Save(settings.RegionPresets, id, DialogInput.Text, shared.Blocked, shared.Keep, out var error);
        if (error != null) { Toast(Loc.T(error), false); return; }
        var name = updated.Last().Name;
        settings.RegionPresets = updated;
        SaveSettings();
        Log.Info($"Regions: imported a shared preset for {state.Game.Name}.");
        if (state != _regionGame) RegionGamePicker.SelectedItem = state.Game;
        if (state == _regionGame) RefreshRegionPresets(id);
        Toast(Loc.F("Preset imported as “{0}”. Not applied: press Apply preset to use it.", name), true);
    }

    async void RegionPresetApply_Click(object sender, RoutedEventArgs e)
    {
        // "✓ Applied" on the button: a preset the same as now changed nothing you could see
        if (RegionPresetPicker.SelectedItem is RegionPreset preset && await ApplyRegionPresetNow(_regionGame, preset)) Mark(sender as FrameworkElement, "Applied");
    }

    /// <summary>A preset picked by hand: on the page (Apply) or in the notification area's menu. Same path, same checks.</summary>
    async Task<bool> ApplyRegionPresetNow(RegionGameState state, RegionPreset preset)
    {
        state.PendingPreset = null;
        return await ApplyRegionPreset(state, preset, onStart: false) == true;
    }

    /// <summary>
    /// Null when the preset can't be used with today's list (nothing changed, said why); else what SetBlocked returned
    /// (a set it refused was confirmed in the notification area as if applied).
    /// </summary>
    async Task<bool?> ApplyRegionPreset(RegionGameState state, RegionPreset preset, bool onStart)
    {
        if (RegionPresets.Resolve(preset, state.Infos) is not { } selection)
        {
            // A shortcut's preset whose regions all left Valve's list keeps the current selection and asks for a new pick
            var gone = RegionPresets.KeptGone(preset, state.Infos);
            if (gone) Log.Warn($"Regions: the preset \"{preset.Name}\" for {state.Game.Name} wasn't applied: none of the regions it kept on is in Valve's list any more.");
            if (Speaks(state))
                Toast(gone ? Loc.T("The regions this preset kept on aren't in Valve's list any more, so nothing changed. Pick the regions again and save the preset.")
                    : Loc.T("This preset no longer leaves a region available. Choose a different preset."), false);
            else if (!gone) Log.Warn($"Regions: skipped the startup preset for {state.Game.Name}, since no region would be left available.");
            return null;
        }
        return await SetBlocked(selection.Blocked, keep: selection.Keep, onStart: onStart, state: state);
    }

    /// <summary>
    /// The startup preset ("Apply when the game starts") stays still after --restore and after Undo system changes: nothing puts the
    /// regions rule back by itself until protection is turned on again (Settings.SystemUndone).
    /// </summary>
    public static bool StartPresetHeld(bool restored, bool systemUndone) => restored || systemUndone;

    /// <summary>
    /// Settings.SystemUndone after you change the regions by hand (a preset, a region, a shortcut, Allow all). In No phone mode Turn on
    /// protection refuses, so this is how the app's rules come back there; elsewhere Turn on protection still does it.
    /// </summary>
    public static bool UndoneAfterRegionsByHand(bool systemUndone, bool noPhone) => systemUndone && !noPhone;

    /// <summary>Why a Preset step waits after Undo system changes: in No phone mode Turn on protection isn't there, the Regions page is.</summary>
    public static string PresetHeldText(bool noPhone) => noPhone
        ? Loc.T("System changes undone. Apply a preset or pick regions in Regions to bring the rules back.")
        : Loc.T("System changes undone. Turn on protection brings the app's rules back.");

    async void RegionGameStarted(RegionGameState state, int pid, DateTime startedAt)
    {
        var settings = state.Settings;
        if (StartPresetHeld(_restored, _s.SystemUndone) || startedAt < _regionPresetWatchSince || startedAt < state.PresetSetAt ||
            RegionPresets.OnStart(settings.RegionPresets, settings.RegionPresetOnStart) is not { } preset) return;
        state.PendingPreset = (pid, startedAt, preset.Id);
        if (!_regionRulesReady || state.Loading) return;
        if (state.Infos == null) await LoadRegions(atStart: false, quiet: true, state: state);
        else await ApplyPendingRegionPreset(state);
    }

    async Task<bool> ApplyPendingRegionPreset(RegionGameState state)
    {
        if (state.PendingPreset is not { } pending) return false;
        state.PendingPreset = null;
        var settings = state.Settings;
        if (StartPresetHeld(_restored, _s.SystemUndone) || pending.Id != settings.RegionPresetOnStart ||
            RegionPresets.OnStart(settings.RegionPresets, pending.Id) is not { } preset) return false;
        try
        {
            using var process = Process.GetProcessById(pending.Pid);
            if (process.StartTime != pending.Start || process.HasExited) return false;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (Win32Exception) { return false; }
        var applied = await ApplyRegionPreset(state, preset, onStart: true);
        AutoBuiltin("startpreset", Loc.F("{0} opened", state.Game.Name), applied == true ? Loc.F("Applied the region preset {0}", preset.Name)
            : Loc.F("The region preset {0} wasn't applied (the Log says why)", preset.Name), applied == true);
        return applied != null;   // tried: the list's read stops here, as before
    }
}
