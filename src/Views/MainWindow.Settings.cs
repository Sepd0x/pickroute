using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SRT.Core;

namespace SRT;

// Settings
public partial class MainWindow
{
    void ApplySettingsToUi()
    {
        _uiLock = true;
        try
        {
            ModeServers.IsChecked = _s.Mode != "all" && !_s.NoPhone && !_s.GameMode;
            ModeGame.IsChecked = _s.Mode != "all" && !_s.NoPhone && _s.GameMode;
            ModeAll.IsChecked = _s.Mode == "all";
            ModeHome.IsChecked = _s.NoPhone;
            DefaultPortBox.Text = DefaultPortOf(_s.DefaultPort.ToString()).ToString();   // a 70000 kept by 1.1.0 shows as the 27015 used
            AutoQueryBox.IsChecked = _s.AutoQuery;
            MethodCombo.SelectedIndex = _s.ChangeMethod == "airplane" ? 1 : 0;
            OffSecondsBox.Text = _s.OffSeconds.ToString();
            AttemptsBox.Text = _s.MaxAttempts.ToString();
            New16Box.IsChecked = _s.RequireNew16;
            GoodLinkBox.IsChecked = _s.RequireGoodLink;
            AutoJoinBox.IsChecked = _s.AutoJoinFollowed;
            SwIpBox.IsChecked = _s.SwitchIp;
            SwAccountBox.IsChecked = _s.SwitchAccount;
            SwRejoinBox.IsChecked = _s.SwitchRejoin;
            SwOpenWithBox.IsChecked = _s.SwitchOpenWith;
            SoundsBox.IsChecked = _s.CommandSounds;
            HotkeySwitchBox.Text = _s.HotkeySwitch;
            HotkeyRejoinBox.Text = _s.HotkeyRejoin;
            CheckUpdatesBox.IsChecked = _s.CheckUpdates;
            CountUpdatesBox.IsChecked = _s.CountUpdateCheck == true;
            CountUpdatesBox.IsEnabled = _s.CheckUpdates;   // with no check there is nothing to count
            ShowContacts();   // Settings > Privacy > What the app contacts, when it is open
            TestVersionsBox.IsChecked = _s.TestVersions;
            ProjectNewsBox.IsChecked = _s.ProjectNews;
            ShowDataUpdates(); ShowUpdateChoice();
            WindowsNoticesBox.IsChecked = _s.WindowsNotices;
            NoticeKeepBox.SelectedIndex = Array.IndexOf(NoticeCenter.KeepDaysChoices, NoticeCenter.KeepDaysOf(_s.NoticeKeepDays));
            AutoBackupBox.IsChecked = _s.AutoBackup;
            DropRemindersBox.IsChecked = _s.DropReminders;
            DropsShownBox.IsChecked = _s.DropsShown;
            DropRemindersBox.IsEnabled = _s.DropsShown;
            KeepOffBox.IsChecked = _s.KeepPcOffPhone;
            LockCs2Box.IsChecked = _s.LockCs2;
            SteamEgressBox.IsChecked = SteamEgressConn.IsChecked = _s.SteamOnEgress;
            SyncConnectionCards();   // Connection's Leak protection card and Keep changing box: the same settings
            AutoModeBox.IsChecked = _s.AutoModeByQuality;
            ApplyDevSettings();
            CleanupBox.IsChecked = _s.CleanupOnExit;
            ProtectOnStartBox.IsChecked = _s.ProtectOnStart;
            UseOffBox.IsChecked = _s.UseWithProtectionOff;
            CloseToTrayBox.IsChecked = _s.CloseToTray;
            AutoStreamerBox.IsChecked = _s.AutoStreamer;
            StatsBox.IsChecked = !_s.StatsOff;
            StatsLine.ToolTip = Loc.T(Telemetry.NoticeSent) + " " + Loc.T("Details in the README, under Telemetry.");
            if (LanguageBox.Items.Count == 1) foreach (var n in Loc.Names) LanguageBox.Items.Add(new ComboBoxItem { Content = n });
            LanguageBox.SelectedIndex = _s.Language is null or "auto" ? 0 : Math.Max(0, Array.FindIndex(Loc.Codes, c => string.Equals(c, _s.Language, StringComparison.OrdinalIgnoreCase)) + 1);
            SideModeBox.SelectedIndex = (int)_s.SideMode;
            LaunchOptsBox.IsChecked = _s.Cs2LaunchOptions;
            LaunchOptsNewBox.IsChecked = _s.Cs2LaunchOptionsNewAccount;
            LaunchOptsNewBox.IsEnabled = _s.Cs2LaunchOptions;   // without the options there is nothing to add
            GameStateBox.IsChecked = _s.GameStateOn;
            (_s.DataWarnGb, DataWarnBox.Text) = DataWarnOnOpen(_s.DataWarnGb);
            _s.DataResetDay = DataResetDayOf(_s.DataResetDay.ToString(System.Globalization.CultureInfo.InvariantCulture));
            DataResetBox.Text = _s.DataResetDay.ToString(System.Globalization.CultureInfo.InvariantCulture);
            ApiKeyBox.Text = _s.SteamApiKey ?? "";
            ApiKeyPwd.Password = _s.SteamApiKey ?? "";
            ShowApiKey(false);
            ApiKeyLostText.Visibility = _s.ApiKeyLost && _s.SteamApiKey == null ? Visibility.Visible : Visibility.Collapsed;
            OptCs2.IsChecked = _s.LaunchCs2;
            OptSilent.IsChecked = _s.SteamSilent;
            OptOffline.IsChecked = _s.SteamOffline;
            OptStreamer.IsChecked = Rec.On || _s.StreamerMode;   // the option, not its effect: OBS open hides usernames without turning this on
            OptStreamer.IsEnabled = !Rec.On;
            AccSort.SelectedItem = AccSort.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _s.AccountSort) ?? AccSort.Items[0];
            ApplyAccountView();
        }
        finally { _uiLock = false; }
    }

    /// <summary>
    /// Connection > Page settings > Mobile data > Monthly data plan, when Settings fill in: the saved GB read as if typed (DataWarnGbOf), which the warning uses
    /// from then on, and the box's text for exactly that value. A 0.04 kept by 1.1.0 showed "0" while the warning was on.
    /// </summary>
    public static (double Gb, string Text) DataWarnOnOpen(double saved)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var gb = DataWarnGbOf(saved.ToString("R", inv));
        return (gb, gb > 0 ? gb.ToString("R", inv) : "0");
    }

    /// <summary>Connection's Steam through the phone, under the modes: the same setting as Settings > Mobile data's switch.</summary>
    void SteamEgressConn_Click(object sender, RoutedEventArgs e)
    {
        SteamEgressBox.IsChecked = SteamEgressConn.IsChecked == true;
        SettingChanged(sender, e);
    }

    void SettingChanged(object sender, RoutedEventArgs e)
    {
        if (_uiLock || !IsLoaded) return;
        _s.ChangeMethod = (MethodCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "data";
        var (offWas, attWas, keyWas) = (_s.OffSeconds, _s.MaxAttempts, _s.SteamApiKey);
        if (int.TryParse(OffSecondsBox.Text, out var off)) _s.OffSeconds = Math.Clamp(off, 1, 60);
        if (int.TryParse(AttemptsBox.Text, out var att)) _s.MaxAttempts = Math.Clamp(att, 1, 10);
        _s.RequireNew16 = New16Box.IsChecked == true;
        _s.RequireGoodLink = GoodLinkBox.IsChecked == true;
        _s.AutoJoinFollowed = AutoJoinBox.IsChecked == true;
        var launchOptsOn = !_s.Cs2LaunchOptions && LaunchOptsBox.IsChecked == true;
        _s.Cs2LaunchOptions = LaunchOptsBox.IsChecked == true;
        _s.Cs2LaunchOptionsNewAccount = LaunchOptsNewBox.IsChecked == true;
        LaunchOptsNewBox.IsEnabled = _s.Cs2LaunchOptions;
        if (launchOptsOn) AddLaunchOptionsIfSteamClosed();
        _s.SwitchIp = SwIpBox.IsChecked == true;
        _s.SwitchAccount = SwAccountBox.IsChecked == true;
        _s.SwitchRejoin = SwRejoinBox.IsChecked == true;
        _s.SwitchOpenWith = SwOpenWithBox.IsChecked == true;
        if (!_s.CommandSounds && SoundsBox.IsChecked == true) Tones.Play(Tones.Kind.Done);   // so you know how they sound
        _s.CommandSounds = SoundsBox.IsChecked == true;
        _s.KeepPcOffPhone = KeepOffBox.IsChecked == true;
        _s.AutoModeByQuality = AutoModeBox.IsChecked == true;
        var guardChanged = _s.LockCs2 != (LockCs2Box.IsChecked == true) || _s.SteamOnEgress != (SteamEgressBox.IsChecked == true);
        _s.LockCs2 = LockCs2Box.IsChecked == true;
        _s.SteamOnEgress = SteamEgressBox.IsChecked == true;
        SteamEgressConn.IsChecked = _s.SteamOnEgress;
        SyncConnectionCards();
        ReadDevSettings();
        if (guardChanged) _ = SyncThenMark(sender as FrameworkElement);
        _s.CleanupOnExit = CleanupBox.IsChecked == true;
        _s.ProtectOnStart = ProtectOnStartBox.IsChecked == true;
        var key = ApiKeyBox.Visibility == Visibility.Visible ? ApiKeyBox.Text : ApiKeyPwd.Password;
        _s.SteamApiKey = string.IsNullOrWhiteSpace(key) ? null : key.Trim();
        if (_s.SteamApiKey != null) ApiKeyLostText.Visibility = Visibility.Collapsed;
        // A box saves when you leave it: "✓ Saved" in it says so, and a number out of range says where it stopped
        if (sender == OffSecondsBox && FieldMark(OffSecondsBox.Text, off, _s.OffSeconds, offWas, 1, 60) is { } offMark) Mark(OffSecondsBox, offMark.Text, offMark.Ok);
        if (sender == AttemptsBox && FieldMark(AttemptsBox.Text, att, _s.MaxAttempts, attWas, 1, 10) is { } attMark) Mark(AttemptsBox, attMark.Text, attMark.Ok);
        if ((sender == ApiKeyBox || sender == ApiKeyPwd) && _s.SteamApiKey != keyWas) Mark((FrameworkElement)sender, _s.SteamApiKey == null ? "Removed" : "Saved");
        OffSecondsBox.Text = _s.OffSeconds.ToString();
        AttemptsBox.Text = _s.MaxAttempts.ToString();
        SaveSettings();
        UpdateQuickInfo();
    }

    public static string UseOffWarning => Loc.T(
        "While protection is off, Servers, Join and Log in with CS2 use your home connection and the app blocks nothing but the regions you turned off.\n\n" +
        "Every server you join sees your home IP. A ban there can reach that IP, and changing the phone's IP won't help with it.\n\n" +
        "Turn on protection (Connection or the tray icon) whenever you want to play through the phone. You can turn this off again here.");

    /// <summary>Settings > Use the app with protection off: a warning before it turns on; turning it off needs none.</summary>
    async void UseOff_Click(object sender, RoutedEventArgs e)
    {
        if (_uiLock || !IsLoaded) return;
        var on = UseOffBox.IsChecked == true;
        if (on && !_s.UseWithProtectionOff && !await Ask(Loc.T("Use the app with protection off?"), UseOffWarning, Loc.T("Use without protection"), danger: true))
        {
            UseOffBox.IsChecked = false;
            return;
        }
        if (on == _s.UseWithProtectionOff) return;
        _s.UseWithProtectionOff = on;
        SaveSettings();
        Log.Info(on ? "Use the app with protection off: on. With protection off, Servers, Join and Log in use your home connection."
                    : "Use the app with protection off: off. With protection off, Servers, Join and Log in wait for protection again.");
        UpdateQuickInfo();
        UpdateStatusUi();   // the red "Home IP" warning in the top bar comes and goes with it
    }

    // ------------------------------------------------------------ Hotkeys: the box takes the combination you press

    // While a box has focus the hotkeys are off, so pressing the current one sets it instead of running it.
    void HotkeyBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e) { if (!_demo) UnregisterHotkeys(); }
    void HotkeyBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e) { if (!_demo && !_closingDone) RegisterHotkeys(); }

    void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var box = (TextBox)sender;
        var rejoin = box == HotkeyRejoinBox;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (key == Key.Tab && mods == ModifierKeys.None) return;   // Tab still moves on
        e.Handled = true;
        if (Hotkey.IsModifier(key) || key is Key.ImeProcessed or Key.DeadCharProcessed) return;
        string text;
        if (key == Key.Escape && mods == ModifierKeys.None) text = rejoin ? Settings.DefaultHotkeyRejoin : Settings.DefaultHotkeySwitch;
        else
        {
            if (Hotkey.Problem(mods, key) is string why) { Toast(why, false); return; }
            text = Hotkey.Format(mods, key);
        }
        if (string.Equals(text, rejoin ? _s.HotkeySwitch : _s.HotkeyRejoin, StringComparison.OrdinalIgnoreCase))
        {
            Toast(rejoin ? Loc.F("{0} is already the Next account key.", text) : Loc.F("{0} is already the rejoin hotkey.", text), false);
            return;
        }
        box.Text = text;
        if (rejoin) _s.HotkeyRejoin = text; else _s.HotkeySwitch = text;
        SaveSettings();
        UpdateQuickInfo();
        UpdateRejoinBtn();
        Log.Info($"{(rejoin ? "Change IP & rejoin" : "Next account")} hotkey: {text}.");
    }

    // ------------------------------------------------------------ Steam Web API key: hidden unless you ask (never while Hide logins is on)

    // Show looked broken: while usernames are hidden the button was greyed out and a click did nothing, with the
    // reason only in its tooltip. It stays clickable now and the click says why the key stays hidden.
    void ApiKeyShow_Click(object sender, RoutedEventArgs e)
    {
        if (HideLogins) { Toast(ApiKeyShowTip(true, _s.StreamerMode || Rec.On, false), Tone.Info); return; }
        ShowApiKey(ApiKeyBox.Visibility != Visibility.Visible);
    }

    void ShowApiKey(bool show)
    {
        show &= !HideLogins;
        // The two boxes always hold the same key; only one is on screen, and it has the key as last typed. Hiding
        // the box already hidden (Hide usernames turned on) copied the old key of the other box over the one just typed.
        var key = ApiKeyPwd.Visibility == Visibility.Visible ? ApiKeyPwd.Password : ApiKeyBox.Text;
        if (ApiKeyBox.Text != key) ApiKeyBox.Text = key;
        if (ApiKeyPwd.Password != key) ApiKeyPwd.Password = key;
        ApiKeyBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ApiKeyPwd.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        ApiKeyShowBtn.Content = show ? Loc.T("Hide") : Loc.T("Show");
        ApiKeyShowBtn.ToolTip = ApiKeyShowTip(HideLogins, _s.StreamerMode || Rec.On, show);
    }

    /// <summary>The Show button of the key: while usernames are hidden it says why, and where that is set (Settings > Privacy).</summary>
    public static string ApiKeyShowTip(bool hide, bool optOn, bool show) =>
        hide ? (optOn ? Loc.T("Hide usernames is on (Settings > Privacy): the key stays hidden.") : Loc.T("OBS or Streamlabs is open (Settings > Privacy): the key stays hidden."))
        : show ? Loc.T("Hides the key") : Loc.T("Shows the key");

    void SwitchSteps_Click(object sender, RoutedEventArgs e)
    {
        NavSettings.IsChecked = true;
        Dispatcher.BeginInvoke(() => GoToGroup(SwitchGroup), DispatcherPriority.Loaded);
    }

    // ------------------------------------------------------------ Settings: the app's own settings in sections, one section at a
    // time (13 groups in one 3660 px page read as the whole app's and nobody found anything). A page's own settings are not here:
    // they open on the page (MainWindow.PagePanel.cs).

    void PageSettings_Loaded(object sender, RoutedEventArgs e)
    {
        SetCount.Text = Loc.T("Settings for the whole app. A page's own settings open on that page.");
        SetCount.TextWrapping = TextWrapping.Wrap;
        // Settings opens at the section you left it on, also after a restart (the demo always at General, for the captures)
        if (!_sectionRead) { _sectionRead = true; _section = LastSection(_s.SettingsSection, _demo); }
        ShowSection(_section);
        if (!_sectionFollows) { _sectionFollows = true; FollowChecked(SetNav, () => _section, ShowSection); }
    }

    bool _sectionFollows;

    /// <summary>
    /// Settings' sections also change when their button is checked without a click: UI Automation's Select (Voice Access, screen
    /// readers, the UI smoke test) checks it and raises no Click, so the button showed picked over General's groups. A click checks it
    /// first and then clicks: the second ShowSection of the same section only scrolls to the top again, as a click on the open one does.
    /// ShowSection checks the buttons itself after it took the new section, so that doesn't come back here.
    /// </summary>
    public static void FollowChecked(Panel nav, Func<string> shown, Action<string> show)
    {
        foreach (var r in nav.Children.OfType<RadioButton>())
            r.Checked += (s, _) => { if ((s as FrameworkElement)?.Tag is string n && n != shown()) show(n); };
    }

    bool _sectionRead;

    /// <summary>The section Settings opens at: the one saved, if it still is one; else General.</summary>
    public static string LastSection(string saved, bool demo) =>
        !demo && saved != null && SectionGroups(saved) != null ? saved : "General";

    void SetNav_Click(object sender, RoutedEventArgs e) => ShowSection((sender as FrameworkElement)?.Tag as string);

    /// <summary>
    /// The space on each side of Settings' list and groups on a wide window (at some sizes things sat on the
    /// left and the right stayed empty): the list (196) and the groups (900 + 52 of margins) sit together in the middle; the
    /// scroll bar stays at the window's edge. 0 while they fill the page.
    /// </summary>
    public static double SettingsPad(double pageWidth) => Math.Max(0, Math.Floor((pageWidth - 196 - 902) / 2));   // 850 + 52

    void PageSettings_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        var pad = SettingsPad(PageSettings.ActualWidth);
        SetNavCol.Width = new GridLength(196 + pad);
        SetSide.Padding = new Thickness(pad, 0, 0, 0);
    }

    /// <summary>Where group <paramref name="i"/> starts in the scroll, 16 px above its name (the first group is at 0).</summary>
    double SettingsGroupTop(int i) =>
        Math.Max(0, ((FrameworkElement)SetGroups.Children[i]).TranslatePoint(new Point(0, 0), SetContent).Y - 16);

    /// <summary>
    /// The app's own settings in the order of Settings' list: each section and the groups it shows (by their English names).
    /// Nothing left out: every group of Settings is in one section, or a page's (PageSettingsGroups), or Modules.
    /// </summary>
    public static readonly (string Name, string[] Groups)[] SettingsSections =
    [
        ("General", ["General", "Notifications"]),
        ("Appearance", ["Appearance"]),
        ("Quick actions and keys", ["Next account", "Hotkeys and sounds"]),
        ("Steam and CS2", ["Steam", "CS2", "Open with CS2"]),
        ("Privacy", ["Privacy"]),
        ("Updates", ["Updates", "Data updates"]),
        ("Maintenance", ["Maintenance", "Backup and restore", "Remove Pickroute"]),
        ("About", ["About", "What's new"]),
    ];

    /// <summary>The pages on and off: the lower list's Modules shows them in Settings, as a section of their own.</summary>
    public static readonly string[] ModuleGroups = ["Pages", "More pages"];

    /// <summary>The section of Settings a group shows in (Modules for the pages on and off), or null for a page's own group.</summary>
    public static string SectionOf(string group) =>
        SettingsSections.FirstOrDefault(s => s.Groups.Contains(group)).Name ?? (ModuleGroups.Contains(group) ? "Modules" : null);

    public static string[] SectionGroups(string section) =>
        section == "Modules" ? ModuleGroups : SettingsSections.FirstOrDefault(s => s.Name == section).Groups;

    string _section = "General";

    /// <summary>Settings shows one section: its name picked in the list, only its groups on the right, from the top.</summary>
    void ShowSection(string name)
    {
        if (name == null || SectionGroups(name) is not { } groups) return;
        _section = name;
        if (!_demo && _s.SettingsSection != name) { _s.SettingsSection = name; SaveSettings(); }
        foreach (var r in SetNav.Children.OfType<RadioButton>()) r.IsChecked = r.Tag as string == name;
        if (SetFind.Text.Length == 0) { SetFound.Children.Clear(); SetFound.Visibility = Visibility.Collapsed; SetNav.Visibility = Visibility.Visible; }
        ShowOnlyGroups(groups);
        SetScroll.ScrollToTop();
    }

    /// <summary>A link to a section of Settings (Privacy's "Open Updates", the page panel's links): Settings opens at it.</summary>
    void SetSectionLink_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string name) return;
        ClosePagePanel();
        NavSettings.IsChecked = true;
        Dispatcher.BeginInvoke(() => ShowSection(name), DispatcherPriority.Loaded);
    }

    /// <summary>Goes to a group wherever it lives: its section of Settings, or its page's panel. The group's name ends up at the top.</summary>
    void GoToGroup(HeaderedContentControl h)
    {
        if (h == null) return;
        var name = Loc.En(h.Header as string);
        if (PagePanelGroups.Children.Contains(h)) { OpenPagePanel(PageOfGroup(name)); h.BringIntoView(); return; }
        ShowSection(SectionOf(name));
        SetContent.UpdateLayout();
        SetScroll.ScrollToVerticalOffset(SettingsGroupTop(SetGroups.Children.IndexOf(h)));
    }

    void SettingsGo(int i)
    {
        if (i >= 0 && i < SetGroups.Children.Count) GoToGroup(SetGroups.Children[i] as HeaderedContentControl);
    }

    /// <summary>Settings > General > Language: saved as "auto" or a code of Loc.Codes; it applies the next time the window opens.</summary>
    void LanguageBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_uiLock || !IsLoaded || LanguageBox.SelectedIndex < 0) return;
        var chosen = LanguageBox.SelectedIndex == 0 ? "auto" : Loc.Codes[LanguageBox.SelectedIndex - 1];
        if (chosen == (_s.Language ?? "auto")) return;
        _s.Language = chosen;
        SaveSettings();
        Toast(LanguageChangedText(_s.CloseToTray && _tray?.Shown == true), true);
    }

    /// <summary>What to do for the new language to apply. With "Close to the notification area" the X only hides the window, so the
    /// language would not change: Quit from the icon's menu closes the app.</summary>
    public static string LanguageChangedText(bool closeToTray) => closeToTray
        ? Loc.T("Language changed. Quit from the icon's menu in the notification area, then open the app again to apply it.")
        : Loc.T("Language changed. Close and open the app to apply it.");

    void SaveSettings() { if (!_demo) Store.Save(Paths.File(AppIds.Files.Settings), _s); }

    // Connection's Turn off protection and the tray's (TrayCommand "off"): always with the question (TurnProtectionOff)
    async void Restore_Click(object sender, RoutedEventArgs e) => await TurnProtectionOff(ask: true);

    // One name for it on screen: protection. What it does is said in plain words (no "kill switch", "block" or "CS2 lock")
    static string TurnOffText => Loc.T("Stops sending your servers and CS2 through the phone, and stops blocking them if it drops. Until you click Turn on protection (on Connection, or in the tray icon), servers see your home IP. " +
        "Your servers stay saved, and the regions you turned off stay off (Regions > Allow all lifts them).");

    /// <summary>The Turn off question. With CS2 open, the server you are on sees the home IP at once: said in the same question.</summary>
    public static string TurnOffAsk(bool cs2Open) => TurnOffText + (cs2Open ? "\n\n" + Cs2OpenHomeNow : "");

    public static string Cs2OpenHomeNow => Loc.T("CS2 is open: if you are on a server, it sees your home IP from now on.");

    void OpenFirewall_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(FirewallConsole()); }
        catch (Exception ex) { Toast(Loc.F("Couldn't open the Firewall: {0}", ex.Message), Tone.Error); return; }
        Toast(FirewallRulesHint, true);
    }

    /// <summary>Every rule of the app starts with this (the kill switch rule is only there with protection on).</summary>
    public static string FirewallRulesHint => Loc.F("In Outbound Rules, the app's rules start with '{0}'.", AppIds.RulePrefix);

    /// <summary>
    /// mmc.exe from System32 with wf.msc, never "open wf.msc" through the shell: as admin, the shell looks up what opens a .msc
    /// file in your own registry too (HKCU\Software\Classes), which any program of yours can change, and it would run as admin.
    /// </summary>
    public static ProcessStartInfo FirewallConsole()
    {
        var sys = Environment.SystemDirectory;
        var psi = new ProcessStartInfo(Path.Combine(sys, "mmc.exe")) { UseShellExecute = false };
        psi.ArgumentList.Add(Path.Combine(sys, "wf.msc"));
        return psi;
    }

    // Both clicks say when nothing opened, instead of looking dead
    void OpenData_Click(object sender, RoutedEventArgs e)
    {
        if (ShellLaunch.OpenAsUser(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{Paths.Data}\"", null) is string why)   // not as admin
            Toast(Loc.F("Couldn't open the settings folder: {0}", why), Tone.Error);
        else Starting();   // Explorer takes a moment to show
    }

    void ApiKeyLink_Click(object sender, RoutedEventArgs e)
    {
        if (OpenUrl("https://steamcommunity.com/dev/apikey") is string why) Toast(why, Tone.Warn);
    }
}
