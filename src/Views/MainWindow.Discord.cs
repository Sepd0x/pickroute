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
            if (DcPlaceBox.SelectedIndex < 0) DcPlaceBox.SelectedIndex = 0;
            DcShowLines();
            DcTypeBox.SelectedIndex = l.Competing ? 1 : 0;
            DcTimeBox.IsChecked = l.ShowTime;
            DcTimeFromBox.SelectedIndex = l.TimeFrom == DiscordTimeFrom.MatchStarted ? 1 : 0;
            DcLargeUrl.Text = l.LargeUrl ?? "";
            DcSmallUrl.Text = l.SmallUrl ?? "";
            DcLargeText.Text = l.LargeText ?? "";
            DcSmallText.Text = l.SmallText ?? "";
            DcLargeLink.Text = l.LargeLink ?? "";
            DcFillProfiles();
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
        DcShowMarkerTarget();
        DcRefresh();
    }

    /// <summary>
    /// The preview's example: CS2 open 1 h 05 min, on a community server (Retakes EU, Mirage), in matchmaking (Premier, round 14, the
    /// match 25 min in) or in the menu.
    /// </summary>
    PresenceState DcSample(DateTime now) => (DcSampleBox?.SelectedIndex ?? 0) switch
    {
        1 => new PresenceState(true, now.AddMinutes(-65), false, PlayWhere.Matchmaking, Score: "CT 8 : 5 T", Round: 14, GameMode: "premier", MatchSince: now.AddMinutes(-25), Phase: MatchPhase.Live),
        2 => new PresenceState(true, now.AddMinutes(-65), true, PlayWhere.Menu),
        _ => new PresenceState(true, now.AddMinutes(-65), true, PlayWhere.Community, "de_mirage", "Retakes EU", Score: "CT 8 : 5 T", Round: 14, GameMode: "casual", MatchSince: now.AddMinutes(-25),
            Players: "8/10", Phase: MatchPhase.Live),
    };

    /// <summary>The place the two lines are written for: null for everywhere (Lines for).</summary>
    PlayWhere? DcPlace => (DcPlaceBox?.SelectedIndex ?? 0) switch
    {
        1 => PlayWhere.Menu,
        2 => PlayWhere.Matchmaking,
        3 => PlayWhere.Community,
        _ => null,
    };

    /// <summary>
    /// The two boxes for the place picked: everywhere's lines (the app's when none), or that place's own, empty when it has none, with
    /// everywhere's lines as the hint in the box.
    /// </summary>
    void DcShowLines()
    {
        var l = Look;
        var was = _dcFilling;
        _dcFilling = true;
        try
        {
            var everywhereD = l.Details ?? DiscordText.DefaultDetails;
            var everywhereS = l.State ?? DiscordText.DefaultState;
            if (DcPlace is not PlayWhere p)
            {
                DcDetailsBox.Text = everywhereD;
                DcStateBox.Text = everywhereS;
                DcDetailsBox.Tag = DiscordText.DefaultDetails;
                DcStateBox.Tag = DiscordText.DefaultState;
                DcPlaceLine.Text = Loc.T("The same two lines wherever you are, or other ones for the menu, matchmaking or a community server.");
            }
            else
            {
                var (d, s) = l.LinesAt(p);
                DcDetailsBox.Text = d ?? "";
                DcStateBox.Text = s ?? "";
                DcDetailsBox.Tag = everywhereD;
                DcStateBox.Tag = everywhereS;
                DcPlaceLine.Text = p == PlayWhere.Community ? Loc.T("Clear both lines to use the lines for everywhere. With Hide usernames on, a community server uses those too.")
                    : Loc.T("Clear both lines to use the lines for everywhere.");
            }
        }
        finally { _dcFilling = was; }
    }

    /// <summary>Lines for: a place with lines of its own says so in the list ("In the menu · own lines").</summary>
    void DcMarkPlaces(DiscordLook l)
    {
        var places = new (PlayWhere? Where, string Name)[] { (null, "Everywhere"), (PlayWhere.Menu, "In the menu"), (PlayWhere.Matchmaking, "In matchmaking"), (PlayWhere.Community, "On a community server") };
        for (var i = 0; i < places.Length && i < DcPlaceBox.Items.Count; i++)
        {
            if (DcPlaceBox.Items[i] is not ComboBoxItem item) continue;
            var (d, s) = places[i].Where is PlayWhere p ? l.LinesAt(p) : (null, null);
            var text = d != null || s != null ? Loc.F("{0} · own lines", Loc.T(places[i].Name)) : Loc.T(places[i].Name);
            if (item.Content as string != text) item.Content = text;
        }
    }

    /// <summary>The preview's column follows the scroll, so the card stays in sight while the left side is long (never past the page's end).</summary>
    void DcScroll_Changed(object sender, ScrollChangedEventArgs e)
    {
        if (DcRightCol == null || DcScroll == null) return;
        if (DcRightCol.Parent is not FrameworkElement grid || DcScroll.Content is not Visual content || !grid.IsDescendantOf(content)) return;
        var room = Math.Max(0, grid.ActualHeight - DcRightCol.ActualHeight);
        var top = grid.TransformToAncestor(content).Transform(new Point()).Y;   // the two columns start under the title
        var y = Math.Clamp(DcScroll.VerticalOffset - top + 16, 0, room);
        if (DcRightCol.RenderTransform is not TranslateTransform tt) DcRightCol.RenderTransform = tt = new TranslateTransform();
        tt.Y = y;
    }

    void DcPlace_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_dcFilling || _s == null || DcDetailsBox == null) return;
        DcShowLines();
        // The preview follows the place being written for
        var sample = DcPlace switch { PlayWhere.Menu => 2, PlayWhere.Matchmaking => 1, PlayWhere.Community => 0, _ => -1 };
        if (sample >= 0 && DcSampleBox.SelectedIndex != sample) DcSampleBox.SelectedIndex = sample;
        DcRefresh();
    }

    /// <summary>Reads the page into the settings, saves, and draws the preview, the counts, the problems and Discord's state.</summary>
    void DcSave()
    {
        if (_dcFilling || _s == null) return;
        var l = Look;
        l.Name = string.IsNullOrWhiteSpace(DcNameBox.Text) ? null : DcNameBox.Text;
        if (DcPlace is PlayWhere p)
            l.SetLinesAt(p, string.IsNullOrWhiteSpace(DcDetailsBox.Text) ? null : DcDetailsBox.Text, string.IsNullOrWhiteSpace(DcStateBox.Text) ? null : DcStateBox.Text);
        else
            l.SetLinesAt(null, DcDetailsBox.Text == DiscordText.DefaultDetails ? null : DcDetailsBox.Text, DcStateBox.Text == DiscordText.DefaultState ? null : DcStateBox.Text);
        l.Competing = DcTypeBox.SelectedIndex == 1;
        l.ShowTime = DcTimeBox.IsChecked == true;
        l.TimeFrom = DcTimeFromBox.SelectedIndex == 1 ? DiscordTimeFrom.MatchStarted : DiscordTimeFrom.Cs2Opened;
        l.LargeUrl = string.IsNullOrWhiteSpace(DcLargeUrl.Text) ? null : DcLargeUrl.Text.Trim();
        l.SmallUrl = string.IsNullOrWhiteSpace(DcSmallUrl.Text) ? null : DcSmallUrl.Text.Trim();
        l.LargeText = string.IsNullOrWhiteSpace(DcLargeText.Text) ? null : DcLargeText.Text;
        l.SmallText = string.IsNullOrWhiteSpace(DcSmallText.Text) ? null : DcSmallText.Text;
        l.LargeLink = string.IsNullOrWhiteSpace(DcLargeLink.Text) ? null : DcLargeLink.Text.Trim();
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
        // The preview shows what Discord gets: Pickroute's pictures only once the site serves them. The site is asked only with Show
        // CS2 on Discord on (never in the demo); with it off nothing goes to Discord, and the preview draws the pictures as picked.
        var asks = DiscordAsksSite(_demo, _s.DiscordPresence, _s.Parts);
        if (asks) DiscordSiteImages.Check(DiscordSiteImages.FilesOf(l), now, () => Dispatcher.BeginInvoke(() => { if (IsLoaded) DcRefresh(); }));
        var a = DiscordText.Activity(sample, l, now, asks ? DiscordSiteImages.Has : null);
        DcDraw(a, l);

        DcCount(DcDetailsCount, DiscordText.Fill(string.IsNullOrEmpty(DcDetailsBox.Text) ? DcDetailsBox.Tag as string : DcDetailsBox.Text, sample, l, now));
        DcCount(DcStateCount, DiscordText.Fill(string.IsNullOrEmpty(DcStateBox.Text) ? DcStateBox.Tag as string : DcStateBox.Text, sample, l, now));
        DcShowImages(l);
        DcTimeFromRow.Visibility = l.ShowTime ? Visibility.Visible : Visibility.Collapsed;   // nothing to count from with the time off
        // Hide usernames (its switch, the streamer mode or recording) empties these on Discord whatever the switches say: the page says so
        DcHiddenNote.Visibility = HideLogins ? Visibility.Visible : Visibility.Collapsed;
        DcMarkPlaces(l);
        DcTimeLine.Text = l.TimeFrom == DiscordTimeFrom.MatchStarted ? Loc.T("Discord counts it from when the match started: 00:25:00 elapsed.")
            : Loc.T("Discord counts it from when CS2 opened: 01:05:00 elapsed.");
        DcShowProfileState();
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

    /// <summary>
    /// The images' boxes: the link box only for My own image, with what is wrong with the link (or that Discord's own file links stop
    /// working, or that the preview couldn't load it); the hover text's hint is the image's own words; nothing to write with no image.
    /// </summary>
    void DcShowImages(DiscordLook l)
    {
        var large = DiscordText.Large(l.LargeImage);
        var small = DiscordText.SmallOf(l.SmallImage);
        var hasLarge = large.Key != "none";
        DcLargeUrl.Visibility = DcLargeFile.Visibility = large.Key == "url" ? Visibility.Visible : Visibility.Collapsed;
        DcSmallUrl.Visibility = DcSmallFile.Visibility = small.Key == "url" && hasLarge ? Visibility.Visible : Visibility.Collapsed;
        DcOwnImageNote.Visibility = large.Key == "url" || small.Key == "url" && hasLarge ? Visibility.Visible : Visibility.Collapsed;
        DcUrlNote(DcLargeUrlNote, large.Key == "url", l.LargeUrl);
        DcUrlNote(DcSmallUrlNote, small.Key == "url" && hasLarge, l.SmallUrl);
        DcLargeText.IsEnabled = DcLargeLink.IsEnabled = hasLarge;
        DcSmallText.IsEnabled = hasLarge && small.Key != "none";
        DcLargeText.Tag = large.Key is "none" or "url" ? "" : Loc.T(large.Alt ?? large.Name);
        DcSmallText.Tag = small.Key is "none" or "url" ? "" : Loc.T(small.Alt ?? small.Name);
        var linkProblem = DiscordText.ImageLinkProblem(l.LargeLink);
        DcLargeLinkProblem.Text = linkProblem ?? "";
        DcLargeLinkProblem.Visibility = linkProblem == null || !hasLarge ? Visibility.Collapsed : Visibility.Visible;
    }

    void DcUrlNote(TextBlock t, bool shown, string url)
    {
        var problem = shown && !string.IsNullOrWhiteSpace(url) ? DiscordText.ImageUrlProblem(url) : null;
        string note = problem;
        var brush = "Bad";
        if (shown && problem == null && !string.IsNullOrWhiteSpace(url))
        {
            if (DiscordText.ExpiresSoon(url)) { note = Loc.T("Links to files sent in Discord stop working after about a day. Put the picture on an image host."); brush = "Warn"; }
            else if (_dcOwnFailed.Contains(url.Trim())) { note = Loc.T("The preview couldn't load this picture. Check that the link opens the picture itself."); brush = "Warn"; }
        }
        t.Text = note ?? "";
        t.Foreground = (Brush)FindResource(brush);
        t.Visibility = note == null ? Visibility.Collapsed : Visibility.Visible;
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
                : m is "{server}" or "{players}" && !l.ShareServer ? Loc.T("Empty: Share the server's name is off")
                : m is "{score}" or "{round}" && !l.ShareScore ? Loc.T("Empty: Share the score is off")
                : Loc.T("Empty in this example");
            b.ToolTip = Loc.T(_dcTips[b]) + "\n" + why;
            // {map}, {server}, {score} and {round} faded while their switch is off: they write nothing then
            b.Opacity = m == "{map}" && !l.ShareMap || m is "{server}" or "{players}" && !l.ShareServer || m is "{score}" or "{round}" && !l.ShareScore ? 0.45 : 1;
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
        // No large image: Discord draws the application's icon there, which for Pickroute's application is the logo
        if (large == null && a != null && DiscordText.AppIdFor(l) == DiscordPresence.ApplicationId) large = DiscordText.SiteImages + "logo.png";
        DcPvLarge.ImageSource = DcPicture(large);
        DcPvImages.ToolTip = (string)a?["assets"]?["large_text"];   // as Discord shows it on hover
        DcPvSmallImg.ToolTip = (string)a?["assets"]?["small_text"];   // the small one has its own, on top of the large one's
        DcPvImages.Visibility = large == null ? Visibility.Collapsed : Visibility.Visible;
        DcPvSmall.ImageSource = DcPicture(small);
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

    // ------------------------------------------------------------ Own images in the preview

    /// <summary>Own pictures already loaded for the preview, by link; links that didn't load; links being loaded now.</summary>
    readonly Dictionary<string, ImageSource> _dcOwn = new();
    readonly HashSet<string> _dcOwnFailed = new();
    readonly HashSet<string> _dcOwnLoading = new();
    System.Windows.Threading.DispatcherTimer _dcOwnTimer;

    /// <summary>
    /// The preview's picture for a link: the app's own copy for the site's images; an own link's picture once loaded. A new own link is
    /// loaded 0.7 s after the typing stops (not once per letter), never in the demo.
    /// </summary>
    ImageSource DcPicture(string url)
    {
        if (url == null) return null;
        if (url == DiscordText.AppIconUrl) url = DiscordText.SiteImages + "logo.png";   // the application's icon is the logo: the app's own copy
        if (url.StartsWith(DiscordText.SiteImages, StringComparison.Ordinal)) return DcImage(url);
        if (_dcOwn.TryGetValue(url, out var img)) return img;
        if (!_demo && !_dcOwnFailed.Contains(url) && !_dcOwnLoading.Contains(url))
        {
            _dcOwnTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _dcOwnTimer.Stop();
            _dcOwnTimer.Tick -= DcOwnTimer_Tick;
            _dcOwnTimer.Tick += DcOwnTimer_Tick;
            _dcOwnTimer.Start();
        }
        return null;
    }

    void DcOwnTimer_Tick(object sender, EventArgs e)
    {
        _dcOwnTimer.Stop();
        var l = Look;
        foreach (var url in new[] { DiscordText.Large(l.LargeImage).Key == "url" ? l.LargeUrl : null, DiscordText.SmallOf(l.SmallImage).Key == "url" ? l.SmallUrl : null })
            if (url != null && DiscordText.ImageUrlProblem(url) == null && !_dcOwn.ContainsKey(url.Trim()) && !_dcOwnFailed.Contains(url.Trim()) && _dcOwnLoading.Add(url.Trim()))
                _ = DcLoadOwn(url.Trim());
    }

    async Task DcLoadOwn(string url)
    {
        var bytes = await DiscordOwnImages.Get(url);
        _dcOwnLoading.Remove(url);
        var img = bytes == null ? null : DcDecode(bytes);
        if (img != null) _dcOwn[url] = img;
        else _dcOwnFailed.Add(url);
        if (IsLoaded) DcRefresh();
    }

    /// <summary>
    /// Upload image…: a picture from this PC for the large or the small image. Checked (PNG, JPEG, GIF or WebP, 8 MB), stripped of
    /// what it carries besides the picture, then sent to catbox.moe only after Upload in a question that says it becomes public there;
    /// its link fills the box (saved and sent like a pasted one). Nothing goes in the demo.
    /// </summary>
    async void DcFile_Click(object sender, RoutedEventArgs e)
    {
        var box = sender == DcSmallFile ? DcSmallUrl : DcLargeUrl;
        var btn = (Button)sender;
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("Pictures") + " (*.png;*.jpg;*.jpeg;*.gif;*.webp)|*.png;*.jpg;*.jpeg;*.gif;*.webp", Title = Loc.T("Choose a picture") };
        if (dlg.ShowDialog(this) != true) return;
        byte[] bytes;
        try
        {
            var info = new FileInfo(dlg.FileName);
            if (info.Length > DiscordUpload.MaxBytes) { Toast(Loc.F("The picture is bigger than {0} MB.", DiscordUpload.MaxBytes / (1024 * 1024)), Tone.Error); return; }
            bytes = await File.ReadAllBytesAsync(dlg.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast(Loc.F("Couldn't read the file: {0}", ex.Message), Tone.Error); return; }
        if (DiscordUpload.Problem(bytes) is string problem) { Toast(problem, Tone.Error); return; }
        var clean = DiscordUpload.Stripped(bytes);
        if (clean == null) { Toast(Loc.T("This picture couldn't be read. Try another, or save it again as PNG."), Tone.Error); return; }
        if (!await Ask(Loc.T("Upload this picture?"),
                Loc.T("It goes to catbox.moe, a free image host, so Discord can show it. Anyone with its link can see it, and it can only be deleted there with a catbox account. Only the picture goes: not the file's name, and not the place or the camera a photo keeps."),
                Loc.T("Upload"), Loc.T("Cancel"))) return;
        if (_demo) { Toast(Loc.T("Nothing is uploaded in the demo."), Tone.Info); return; }
        btn.IsEnabled = false;
        var was = btn.Content;
        btn.Content = Loc.T("Uploading…");
        try
        {
            var (link, error) = await DiscordUpload.Send(clean);
            if (link == null) { Log.Warn("Discord: the picture wasn't uploaded (" + error + ")."); Toast(error, Tone.Error); return; }
            Log.Info("Discord: a picture from this PC was uploaded to catbox.moe for the " + (box == DcSmallUrl ? "small" : "large") + " image.");
            box.Text = link;   // saved and sent like a pasted link (DcText_Changed)
            Toast(Loc.T("Uploaded. Its link is in the box."), Tone.Ok);
        }
        finally
        {
            btn.Content = was;
            btn.IsEnabled = true;
        }
    }

    /// <summary>A picture's bytes (already checked to start as PNG, JPEG, GIF or WebP) as a small frozen image, or null if it doesn't decode.</summary>
    static ImageSource DcDecode(byte[] bytes)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.StreamSource = new MemoryStream(bytes);
            b.DecodePixelWidth = 144;
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException) { return null; }
    }

    // ------------------------------------------------------------ Saved looks

    /// <summary>The saved looks in their box; the one that is the page's look now is picked (none when the page differs from all).</summary>
    void DcFillProfiles()
    {
        var was = _dcFilling;
        _dcFilling = true;
        try
        {
            var list = _s.DiscordProfiles ??= [];
            DcProfileBox.ItemsSource = list.Select(p => p.Name).ToList();
            var match = DiscordProfiles.Matching(list, Look);
            DcProfileBox.SelectedIndex = match == null ? -1 : list.IndexOf(match);
            if (match != null) DcProfileName.Text = match.Name;
        }
        finally { _dcFilling = was; }
        DcShowProfileState();
    }

    /// <summary>The line under the saved looks, and what Save and Delete can do now.</summary>
    void DcShowProfileState()
    {
        if (DcProfileBox == null || _s == null) return;
        var list = _s.DiscordProfiles ??= [];
        var match = DiscordProfiles.Matching(list, Look);
        if (!_dcFilling && DcProfileBox.SelectedIndex != (match == null ? -1 : list.IndexOf(match)))
        {
            _dcFilling = true;
            try { DcProfileBox.SelectedIndex = match == null ? -1 : list.IndexOf(match); }
            finally { _dcFilling = false; }
        }
        var name = DcProfileName.Text?.Trim();
        var problem = string.IsNullOrEmpty(name) ? null : DiscordProfiles.NameProblem(name);
        var replaces = list.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        DcProfileSave.IsEnabled = problem == null && !string.IsNullOrEmpty(name) && (replaces || list.Count < DiscordProfiles.Max);
        DcProfileDelete.IsEnabled = DcProfileBox.SelectedIndex >= 0;
        DcProfileLine.Text = problem
            ?? (!replaces && list.Count >= DiscordProfiles.Max && !string.IsNullOrEmpty(name) ? Loc.F("Up to {0} presets: delete one first.", DiscordProfiles.Max)
            : match != null ? Loc.F("Using {0}. Changes here aren't saved in it until you press Save.", match.Name)
            // The name still says the preset in use, and the page moved on from it: changes waiting for Save
            : replaces ? Loc.F("{0} has changes that aren't saved. Press Save to keep them.", list.First(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Name)
            : list.Count == 0 ? Loc.T("Save this page as a preset to come back to it in one click. Up to 10.")
            : Loc.T("This page isn't saved as a preset. Pick one, or name it and press Save."));
        DcProfileLine.Foreground = (Brush)FindResource(problem != null ? "Bad" : match == null && replaces ? "Warn" : "Faint");
    }

    void DcProfileName_Changed(object sender, TextChangedEventArgs e) { if (!_dcFilling) DcShowProfileState(); }

    void DcProfileSave_Click(object sender, RoutedEventArgs e)
    {
        var name = DcProfileName.Text?.Trim();
        if (!DiscordProfiles.Save(_s.DiscordProfiles ??= [], name, Look)) return;
        SaveSettings();
        Log.Info("Discord: look saved.");
        DcFillProfiles();
    }

    async void DcProfileDelete_Click(object sender, RoutedEventArgs e)
    {
        var list = _s.DiscordProfiles ??= [];
        if (DcProfileBox.SelectedIndex < 0 || DcProfileBox.SelectedIndex >= list.Count) return;
        var p = list[DcProfileBox.SelectedIndex];
        if (!await Ask(Loc.F("Delete {0}?", p.Name), Loc.T("The preset goes. What the page shows now stays as it is."), Loc.T("Delete"), Loc.T("Cancel"))) return;
        list.Remove(p);
        SaveSettings();
        DcProfileName.Text = "";
        DcFillProfiles();
    }

    /// <summary>
    /// A saved look picked: it becomes the page's look (Show CS2 on Discord stays). A look on the page that isn't saved anywhere and isn't
    /// the app's own is asked about first, so it isn't lost by a slip.
    /// </summary>
    async void DcProfile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_dcFilling || _s == null) return;
        var list = _s.DiscordProfiles ??= [];
        var at = DcProfileBox.SelectedIndex;
        if (at < 0 || at >= list.Count || list[at].Look is not DiscordLook chosen) return;
        if (chosen.SameAs(Look)) return;
        if (!Look.IsDefault && DiscordProfiles.Matching(list, Look) == null
            && !await Ask(Loc.F("Use {0}?", list[at].Name), Loc.T("This page isn't saved as a preset. It's replaced by the one you picked."), Loc.T("Use it"), Loc.T("Cancel")))
        {
            DcShowProfileState();
            return;
        }
        // Its map, server and score switches come with it: each was asked when it was turned on, before the look was saved here
        _s.DiscordLook = chosen.Copy();
        SaveSettings();
        Log.Info("Discord: a saved look is in use.");
        DcProfileName.Text = list[at].Name;
        ShowDiscordPage();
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
        // On and working, but something Discord shows isn't what the page says: why, and what fixes it
        if (_s.DiscordPresence && !_dcPaused && !_demo && brush is "Good" or "Accent" && DcStateNote(Look) is string note)
            (brush, line) = ("Warn", note);
        DcStateMark.Brush = (Brush)FindResource(brush);
        DcStateTitle.Text = title;
        DcStateLine.Text = line;
    }

    /// <summary>
    /// What keeps Discord from showing all the page says, or null: CS2 opened before the app wrote its Game State Integration file
    /// (a restart fixes it), or a picture of Pickroute's the site doesn't serve yet (Discord shows Pickroute's icon until it does).
    /// </summary>
    string DcStateNote(DiscordLook l) => DiscordStateNote(Steam.Cs2Running && _gsiNeedsRestart, DiscordSiteImages.FilesOf(l).Any(DiscordSiteImages.Missing));

    /// <summary>The note under the Discord page's state (see <see cref="DcStateNote"/>); the restart first, it is the one you can act on.</summary>
    public static string DiscordStateNote(bool restartCs2, bool sitePictureMissing) =>
        restartCs2 ? Loc.T("Restart CS2 so Discord sees the map and the match: CS2 was already open when the app added its file.")
        : sitePictureMissing ? Loc.T("Pickroute's pictures aren't on its site yet, so Discord shows Pickroute's icon instead. They show by themselves once they are.")
        : null;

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

    void DcLine_Focus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        _dcLastLine = sender as TextBox;
        DcShowMarkerTarget();
    }

    /// <summary>Above the markers: the box a click puts one in (the one typed in last; the first line until then).</summary>
    void DcShowMarkerTarget() =>
        DcMarkerTarget.Text = Loc.F("Insert into: {0}",Loc.T(System.Windows.Automation.AutomationProperties.GetName(_dcLastLine ?? DcDetailsBox)));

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
