using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SRT.Core;

namespace SRT;

// The Discord page: what Discord shows while CS2 is open, as each person writes it (Core/DiscordLook.cs), with a preview drawn as
// Discord draws an activity. Every change is saved at once and goes to Discord on the next tick (MainWindow.Extras.cs, WatchDiscord).
public partial class MainWindow
{
    bool _dcFilling;
    TextBox _dcLastLine;

    DiscordLook Look => _s.DiscordLook ??= new DiscordLook();

    void ShowDiscordPage()
    {
        _dcFilling = true;
        try
        {
            var l = Look;
            DcOnBox.IsChecked = _s.DiscordPresence;
            DcNameBox.Text = l.Name ?? "";
            DcDetailsBox.Text = l.Details ?? DiscordText.DefaultDetails;
            DcStateBox.Text = l.State ?? DiscordText.DefaultState;
            DcTypeBox.SelectedIndex = l.Competing ? 1 : 0;
            DcTimeBox.IsChecked = l.ShowTime;
            DcLargeBox.ItemsSource = DiscordText.Images.Where(i => !i.Small).Select(i => Loc.T(i.Name)).ToList();
            DcSmallBox.ItemsSource = DiscordText.Images.Where(i => i.Small).Select(i => Loc.T(i.Name)).ToList();
            DcLargeBox.SelectedIndex = Array.FindIndex(DiscordText.Images.Where(i => !i.Small).ToArray(), i => i == DiscordText.Large(l.LargeImage));
            DcSmallBox.SelectedIndex = Array.FindIndex(DiscordText.Images.Where(i => i.Small).ToArray(), i => i == DiscordText.SmallOf(l.SmallImage));
            var b = l.Buttons ?? [];
            DcB1Label.Text = b.ElementAtOrDefault(0)?.Label ?? "";
            DcB1Url.Text = b.ElementAtOrDefault(0)?.Url ?? "";
            DcB2Label.Text = b.ElementAtOrDefault(1)?.Label ?? "";
            DcB2Url.Text = b.ElementAtOrDefault(1)?.Url ?? "";
            DcMapBox.IsChecked = l.ShareMap;
            DcServerBox.IsChecked = l.ShareServer;
            DcScoreBox.IsChecked = l.ShareScore;
            DcAppIdBox.Text = l.OwnAppId ?? "";
            DcShowAdvanced(!string.IsNullOrWhiteSpace(l.OwnAppId));
            if (DcSampleBox.SelectedIndex < 0) DcSampleBox.SelectedIndex = 0;
        }
        finally { _dcFilling = false; }
        DcRefresh();
    }

    /// <summary>The preview's example: CS2 open 1 h 05 min, on a community server (Retakes EU, Mirage), in matchmaking or in the menu.</summary>
    PresenceState DcSample(DateTime now) => (DcSampleBox?.SelectedIndex ?? 0) switch
    {
        1 => new PresenceState(true, now.AddMinutes(-65), false, PlayWhere.Matchmaking, Score: "CT 8 : 5 T"),
        2 => new PresenceState(true, now.AddMinutes(-65), true, PlayWhere.Menu),
        _ => new PresenceState(true, now.AddMinutes(-65), true, PlayWhere.Community, "de_mirage", "Retakes EU", Score: "CT 8 : 5 T"),
    };

    /// <summary>Reads the page into the settings, saves, and draws the preview, the counts, the problems and Discord's state.</summary>
    void DcSave()
    {
        if (_dcFilling || _s == null) return;
        var l = Look;
        l.Name = string.IsNullOrWhiteSpace(DcNameBox.Text) ? null : DcNameBox.Text;
        l.Details = DcDetailsBox.Text == DiscordText.DefaultDetails ? null : DcDetailsBox.Text;
        l.State = DcStateBox.Text == DiscordText.DefaultState ? null : DcStateBox.Text;
        l.Competing = DcTypeBox.SelectedIndex == 1;
        l.ShowTime = DcTimeBox.IsChecked == true;
        var large = DiscordText.Images.Where(i => !i.Small).ElementAtOrDefault(DcLargeBox.SelectedIndex);
        var small = DiscordText.Images.Where(i => i.Small).ElementAtOrDefault(DcSmallBox.SelectedIndex);
        if (large != null) l.LargeImage = large.Key;
        if (small != null) l.SmallImage = small.Key;
        // Kept as typed, also half-written: only the good ones go to Discord (DiscordText.GoodButtons)
        l.Buttons = new[] { (DcB1Label.Text, DcB1Url.Text), (DcB2Label.Text, DcB2Url.Text) }
            .Where(x => !string.IsNullOrWhiteSpace(x.Item1) || !string.IsNullOrWhiteSpace(x.Item2))
            .Select(x => new DiscordButton { Label = x.Item1, Url = x.Item2 }).ToList();
        l.ShareMap = DcMapBox.IsChecked == true;
        l.ShareServer = DcServerBox.IsChecked == true;
        l.ShareScore = DcScoreBox.IsChecked == true;
        l.OwnAppId = string.IsNullOrWhiteSpace(DcAppIdBox.Text) ? null : DcAppIdBox.Text.Trim();
        SaveSettings();
        DcRefresh();
    }

    void DcRefresh()
    {
        if (_s == null || DcCardBox == null) return;
        var now = DateTime.UtcNow;
        var l = Look;
        var sample = DcSample(now);
        var a = DiscordText.Activity(sample, l, now);
        DcDraw(a, l);

        DcCount(DcDetailsCount, DiscordText.Fill(l.Details ?? DiscordText.DefaultDetails, sample, l, now));
        DcCount(DcStateCount, DiscordText.Fill(l.State ?? DiscordText.DefaultState, sample, l, now));
        DcMarkerTips(sample, l, now);
        DcCardBox.Opacity = _s.DiscordPresence ? 1 : 0.5;
        DcPvOffNote.Visibility = _s.DiscordPresence ? Visibility.Collapsed : Visibility.Visible;
        DcShowProblem(DcB1Problem, DcB1Label.Text, DcB1Url.Text);
        DcShowProblem(DcB2Problem, DcB2Label.Text, DcB2Url.Text);
        var idProblem = DiscordText.AppIdProblem(DcAppIdBox.Text);
        DcAppIdProblem.Text = idProblem ?? "";
        DcAppIdProblem.Visibility = idProblem == null ? Visibility.Collapsed : Visibility.Visible;
        DcResetBtn.IsEnabled = !l.IsDefault;
        DcSmallBox.IsEnabled = DiscordText.Large(l.LargeImage).Key != "none";   // the small image goes only on a large one
        DcShowState();
    }

    /// <summary>"112/128" next to a line, only from 100 characters: the limit matters only near it.</summary>
    static void DcCount(TextBlock t, string filled)
    {
        var n = filled?.Length ?? 0;
        t.Text = $"{n}/{DiscordText.MaxText}";
        t.Visibility = n >= 100 ? Visibility.Visible : Visibility.Collapsed;
    }

    readonly Dictionary<Button, string> _dcTips = new();

    /// <summary>Each marker's tip says what it writes now, in the preview's example ("{mode} → Community server"), or why it's empty.</summary>
    void DcMarkerTips(PresenceState sample, DiscordLook l, DateTime now)
    {
        foreach (var b in DcMarkers.Children.OfType<Button>())
        {
            if (b.Tag is not string m) continue;
            if (!_dcTips.ContainsKey(b)) _dcTips[b] = b.ToolTip as string ?? "";
            var value = DiscordText.Fill(m, sample, l, now);
            var why = value != null ? "→ " + value
                : m == "{map}" && !l.ShareMap ? Loc.T("Empty: Share the map is off")
                : m == "{server}" && !l.ShareServer ? Loc.T("Empty: Share the server's name is off")
                : m == "{score}" && !l.ShareScore ? Loc.T("Empty: Share the score is off")
                : Loc.T("Empty in this example");
            b.ToolTip = Loc.T(_dcTips[b]) + "\n" + why;
            // {map}, {server} and {score} faded while their switch is off: they write nothing then
            b.Opacity = m == "{map}" && !l.ShareMap || m == "{server}" && !l.ShareServer || m == "{score}" && !l.ShareScore ? 0.45 : 1;
        }
    }

    static void DcShowProblem(TextBlock t, string label, string url)
    {
        var p = string.IsNullOrWhiteSpace(label) && string.IsNullOrWhiteSpace(url) ? null : DiscordText.ButtonProblem(label, url);
        t.Text = p ?? "";
        t.Visibility = p == null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The preview: the same activity that goes to Discord, drawn as Discord draws it (the images from the app, not the internet).</summary>
    void DcDraw(JsonObject a, DiscordLook l)
    {
        DcPvTop.Text = l.Competing ? Loc.T("Competing in") : Loc.T("Playing");
        var appName = DcAppName(l);   // also the line under the Application ID
        DcPvName.Text = (string)a?["name"] ?? appName;
        DcTypeLine.Text = Loc.F("Playing {0} or Competing in {0}.", DcPvName.Text);
        DcSetLine(DcPvDetails, (string)a?["details"]);
        DcSetLine(DcPvState, (string)a?["state"]);
        var start = a?["timestamps"]?["start"] is JsonNode s ? (long?)s : null;
        DcPvTime.Visibility = start == null ? Visibility.Collapsed : Visibility.Visible;
        if (start != null)
        {
            var t = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(start.Value);
            DcPvTime.Text = Loc.F("{0} elapsed", $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}");
        }
        var large = (string)a?["assets"]?["large_image"];
        var small = (string)a?["assets"]?["small_image"];
        DcPvLarge.ImageSource = DcImage(large);
        DcPvImages.ToolTip = (string)a?["assets"]?["large_text"];   // as Discord shows it on hover
        DcPvImages.Visibility = large == null ? Visibility.Collapsed : Visibility.Visible;
        DcPvSmall.ImageSource = DcImage(small);
        DcPvSmallRing.Visibility = DcPvSmallImg.Visibility = small == null ? Visibility.Collapsed : Visibility.Visible;
        var buttons = a?["buttons"] as JsonArray;
        DcPvB1Text.Text = (string)buttons?.ElementAtOrDefault(0)?["label"] ?? "";
        DcPvB2Text.Text = (string)buttons?.ElementAtOrDefault(1)?["label"] ?? "";
        DcPvB1.Visibility = buttons?.Count >= 1 ? Visibility.Visible : Visibility.Collapsed;
        DcPvB2.Visibility = buttons?.Count >= 2 ? Visibility.Visible : Visibility.Collapsed;
        DcPvButtons.Visibility = buttons?.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    string _dcAsked;

    /// <summary>
    /// The name on top: Pickroute, or the real name of an own application as Discord has it (asked once, the preview and the line under
    /// the ID follow when it comes). Until it comes, or when Discord doesn't know the ID, the ID itself shows, never a made-up name.
    /// </summary>
    string DcAppName(DiscordLook l)
    {
        var id = DiscordText.AppIdFor(l);
        var own = DiscordPresence.IsId(id) && id != DiscordPresence.ApplicationId;
        string line = null;
        string name = "Pickroute";
        if (own)
        {
            var known = DiscordApps.Known(id);
            name = known ?? Loc.F("Application {0}", id);
            line = known != null ? Loc.F("Discord shows it as {0}.", known) : _dcAsked == id + ":none" ? Loc.T("Discord doesn't know this Application ID.") : Loc.T("Asking Discord for its name…");
            if (known == null && _dcAsked != id && _dcAsked != id + ":none" && !_demo)
            {
                _dcAsked = id;
                _ = DcAskName(id);
            }
        }
        DcAppIdName.Text = line ?? "";
        DcAppIdName.Visibility = line == null ? Visibility.Collapsed : Visibility.Visible;
        return name;
    }

    async Task DcAskName(string id)
    {
        var name = await DiscordApps.Name(id);
        if (name == null && _dcAsked == id) _dcAsked = id + ":none";
        if (IsLoaded) DcRefresh();
    }

    static void DcSetLine(TextBlock t, string text)
    {
        t.Text = text ?? "";
        t.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    static readonly Dictionary<string, ImageSource> _dcImages = new();

    /// <summary>An image of the activity from the app's own copy (src/Assets/Discord), by its file name in the site's URL.</summary>
    static ImageSource DcImage(string url)
    {
        if (url == null || !url.StartsWith(DiscordText.SiteImages, StringComparison.Ordinal)) return null;
        var file = url[DiscordText.SiteImages.Length..];
        if (_dcImages.TryGetValue(file, out var img)) return img;
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.UriSource = new Uri("pack://application:,,,/Assets/Discord/" + file, UriKind.Absolute);
            b.DecodePixelWidth = 144;
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.EndInit();
            b.Freeze();
            return _dcImages[file] = b;
        }
        catch (Exception ex) when (ex is IOException or UriFormatException or NotSupportedException) { return null; }
    }

    /// <summary>Under the preview: off, waiting for an application ID, on with CS2 closed, showing, or Discord not answering.</summary>
    void DcShowState()
    {
        var id = DiscordText.AppIdFor(Look);
        var (brush, title, line) =
            !_s.DiscordPresence ? ("Faint", Loc.T("Off"), Loc.T("Nothing goes to Discord."))
            : _dcPaused ? ("Warn", Loc.T("Paused by Pickroute"), Loc.T("Discord is off for now while something is fixed. It comes back on by itself."))
            : _demo ? ("Good", Loc.T("Showing on Discord"), Loc.T("Changes go to Discord within 15 seconds."))   // the demo has no Discord: as it looks when it works
            : !DiscordPresence.IsId(id) ? ("Warn", Loc.T("Waiting for Pickroute's Discord application"), Loc.T("It comes with an update. Until then it works with your own Application ID, under Advanced."))
            : !Steam.Cs2Running ? ("Accent", Loc.T("On"), Loc.T("Discord shows it while CS2 is open."))
            : _discord?.Connected == true ? ("Good", Loc.T("Showing on Discord"), Loc.T("Changes go to Discord within 15 seconds."))
            : ("Warn", Loc.T("Discord didn't answer"), Loc.T("Open Discord on this PC. The app tries again every minute."));
        DcStateMark.Brush = (Brush)FindResource(brush);
        DcStateTitle.Text = title;
        DcStateLine.Text = line;
    }

    void DcOn_Click(object sender, RoutedEventArgs e)
    {
        _s.DiscordPresence = DcOnBox.IsChecked == true;
        Log.Info("Discord Rich Presence " + (_s.DiscordPresence ? "on" : "off") + ".");
        SaveSettings();
        if (!_s.DiscordPresence) StopDiscord();
        DcRefresh();
    }

    void DcText_Changed(object sender, TextChangedEventArgs e) => DcSave();
    void DcPick_Changed(object sender, SelectionChangedEventArgs e) => DcSave();
    async void DcPick_Click(object sender, RoutedEventArgs e)
    {
        // The map and the server's name go out to everyone who sees the profile: asked once each time it's turned on
        if (sender == DcServerBox && DcServerBox.IsChecked == true && !_demo
            && !await Ask(Loc.T("Share the server's name?"), Loc.T("Everyone who sees your Discord profile sees the name of the server you're on, and can find it and join you there. Never its IP."), Loc.T("Share"), Loc.T("Cancel")))
            DcServerBox.IsChecked = false;
        if (sender == DcMapBox && DcMapBox.IsChecked == true && !_demo
            && !await Ask(Loc.T("Share the map?"), Loc.T("Everyone who sees your Discord profile sees the map you're on."), Loc.T("Share"), Loc.T("Cancel")))
            DcMapBox.IsChecked = false;
        DcSave();
    }
    void DcSample_Changed(object sender, SelectionChangedEventArgs e) { if (!_dcFilling) DcRefresh(); }

    void DcLine_Focus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) => _dcLastLine = sender as TextBox;

    /// <summary>A marker goes where the cursor was in the line last typed in (the first line if none), with a space before it when needed.</summary>
    void DcMarker_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string marker) return;
        var box = _dcLastLine ?? DcDetailsBox;
        var at = Math.Clamp(box.CaretIndex, 0, box.Text.Length);
        var add = (at > 0 && !char.IsWhiteSpace(box.Text[at - 1]) ? " " : "") + marker;
        box.Text = box.Text.Insert(at, add);
        box.Focus();
        box.CaretIndex = at + add.Length;
    }

    /// <summary>Advanced folds: open with an own Application ID, closed otherwise; Show and Hide on its title's line.</summary>
    void DcShowAdvanced(bool open)
    {
        DcAdvancedBody.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        DcAdvancedBtn.Content = open ? Loc.T("Hide") : Loc.T("Show");
        System.Windows.Automation.AutomationProperties.SetName(DcAdvancedBtn, open ? Loc.T("Hide Advanced") : Loc.T("Show Advanced"));
    }

    void DcAdvanced_Click(object sender, RoutedEventArgs e) => DcShowAdvanced(DcAdvancedBody.Visibility != Visibility.Visible);

    void DcPortal_Click(object sender, RoutedEventArgs e) => OpenUrl("https://discord.com/developers/applications");

    async void DcReset_Click(object sender, RoutedEventArgs e)
    {
        if (!await Ask(Loc.T("Reset Discord to default?"), Loc.T("Your name, lines, images, buttons and Application ID go back to how the app comes. Show CS2 on Discord stays as it is."),
                Loc.T("Reset"), Loc.T("Cancel")))
            return;
        _s.DiscordLook = new DiscordLook();
        SaveSettings();
        Log.Info("Discord: back to the default look.");
        ShowDiscordPage();
    }
}
