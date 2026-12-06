using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SRT.Core;

namespace SRT;

// The share card (Core/ShareCard.cs has its words, ShareCardView.cs draws it): Share result on the Network test page, and the toast after
// a server that banned an IP let you back in with the phone's new one. It only reads what was already measured (the Network test's
// history, the ban marks): nothing here measures, routes or touches the firewall. Before the picture is made every word goes past
// PersonalWords() and the servers' names and addresses; Hide usernames and streamer mode leave the city and the date out.

/// <summary>
/// The share toast after a beaten ban, once per server while the app is open. A server counts as offered only when the toast shows: a
/// join that ends (a kick, another server, CS2 closed) before its minute leaves the server free for the next join. With two joins of
/// the same server inside the minute, only the latest one can offer.
/// </summary>
public sealed class ShareOfferGate
{
    readonly HashSet<string> _offered = new();
    readonly Dictionary<string, long> _waiting = new();
    long _joins;

    public bool Offered(string server) => server != null && _offered.Contains(server);

    /// <summary>A join starts its minute: its number, or 0 when the server already had its offer.</summary>
    public long Join(string server)
    {
        if (server == null || _offered.Contains(server)) return 0;
        return _waiting[server] = ++_joins;
    }

    /// <summary>The minute is over: true, and the server is offered from now on, only for the server's latest join and only if it is still there.</summary>
    public bool Offer(string server, long join, bool stillThere)
    {
        if (server == null || join == 0 || !_waiting.TryGetValue(server, out var latest) || latest != join) return false;
        _waiting.Remove(server);
        return stillThere && _offered.Add(server);
    }
}

public partial class MainWindow
{
    /// <summary>
    /// The ban a join beat: a ban taken with another IP (CS2's console said it, so the mark has the IP), not ended, on this server or its
    /// community, while the servers now see <paramref name="ip"/> through the phone. Null on the home connection, without the IP of now,
    /// with the same IP, or for a mark made by hand.
    /// </summary>
    public static ServerBan BeatenBan(IEnumerable<(string Account, IEnumerable<KeyValuePair<string, ServerBan>> Bans)> accounts, string key, string name, string network,
        string ip, bool onHome)
    {
        if (onHome || string.IsNullOrEmpty(ip) || key == null) return null;
        foreach (var (_, bans) in accounts ?? Enumerable.Empty<(string, IEnumerable<KeyValuePair<string, ServerBan>>)>())
            foreach (var (k, b) in bans ?? Enumerable.Empty<KeyValuePair<string, ServerBan>>())
                if (b?.Ip != null && b.Ip != ip && !b.Over && (k == key || ServerNetwork.Same(k, b.Name, b.Network, key, name, network))) return b;
        return null;
    }

    /// <summary>The servers where the card was offered in this run (once each), and the joins waiting for their minute.</summary>
    readonly ShareOfferGate _shareOffered = new();

    /// <summary>
    /// CS2 joined <paramref name="server"/>: if it had banned an IP and the phone's new one got in, a minute later (still there, no
    /// kick since) a toast offers the card. Only with the phone features on, once per server while the app is open; a join that
    /// ends before its minute leaves the offer to the next join.
    /// </summary>
    async void OfferShareAfterJoin(string server)
    {
        if (_demo || server == null || !PhoneNotices(_s.Parts, _demo) || _shareOffered.Offered(server)) return;
        var si = _servers.FirstOrDefault(x => x.Key == server);
        var ip = ServersSeeIp();
        var ban = BeatenBan(AllAccounts.Select(a => (a.Name, (IEnumerable<KeyValuePair<string, ServerBan>>)a.Meta.ServerBans ?? Array.Empty<KeyValuePair<string, ServerBan>>())),
            server, si?.ServerName, si?.Network, ip, PingedOnHome);
        if (ban == null) return;
        var join = _shareOffered.Join(server);
        if (join == 0) return;
        var joinedAt = DateTime.Now;
        await Task.Delay(TimeSpan.FromSeconds(60));
        // Kicked again, or gone somewhere else: nothing to share (yet: the next join of this server waits its own minute)
        if (!_shareOffered.Offer(server, join, _consoleServer == server && _lastKickAt < joinedAt && Steam.Cs2Running)) return;
        var newRange = IpRange.Slash16(ip) != null && IpRange.Slash16(ban.Ip) != null ? !IpRange.Same16(ip, ban.Ip) : (bool?)null;
        Log.Ok($"Back in on {server} with the phone's new IP: the ban there was on another IP.");
        Toast(Loc.F("Back in on {0} with a new IP: the ban was on the old one.", si?.Title ?? server), Tone.Ok, Loc.T("Share result"),
            () => ShareCard_Open(ShareKind.BanBeaten, newRange));
    }

    void NtShare_Click(object sender, RoutedEventArgs e) => _ = ShareCard_Open(ShareKind.Compare, null);

    /// <summary>The card from what the app has now: the Network test's last phone and home tests and their region.</summary>
    ShareFacts ShareFactsNow(ShareKind kind, bool? newRange)
    {
        var h = NtHistory;
        // One place and one date for both sides only when both were measured there and then (ShareCard.CompareOf)
        var (region, measured) = ShareCard.CompareOf(h.Phone, h.Home);
        var info = region == null ? null : _cs2Regions?.Infos?.FirstOrDefault(r => r.Id == region);
        var when = kind == ShareKind.BanBeaten ? AppClock.UtcNow : measured;
        return new ShareFacts
        {
            Kind = kind, Phone = ShareSide.Of(h.Phone), Home = ShareSide.Of(h.Home), NewRange = newRange, Continent = info?.Continent, City = info?.City,
            Place = SharePlace.None, Hide = HideLogins, When = when?.ToLocalTime(),
        };
    }

    /// <summary>Everything the card must never show: PersonalWords() plus the servers' names, labels and addresses, and the IPs of now.</summary>
    List<string> ShareCardWords() => PersonalWords()
        .Concat(_servers.SelectMany(s => new[] { s.ServerName, s.Label, s.Network, s.Ip }))
        .Concat(new[] { _egressPublic, _homePublic, _s.LastHomeIp })
        .Where(w => !string.IsNullOrWhiteSpace(w)).Distinct().ToList();

    /// <summary>The card as a picture, or null when a word of the app's own would give something away (never seen: the check is the last guard).</summary>
    BitmapSource ShareCardImage(ShareFacts f)
    {
        var text = ShareCard.Safe(ShareCard.Build(f), ShareCardWords());
        if (text == null) { Log.Warn("Share card not made: a word on it matched something personal."); return null; }
        return ShareCardView.Render(ShareCardView.Visual(text, SideLogo.Source));
    }

    /// <summary>
    /// The preview: the picture, the place to show (none at the start, the region, or the region and its city, not with Hide
    /// usernames), Copy image and Save PNG. The Network test's card needs a phone or home test under load first: it is what puts the
    /// two side by side.
    /// </summary>
    async Task ShareCard_Open(ShareKind kind, bool? newRange)
    {
        var facts = ShareFactsNow(kind, newRange);
        if (kind == ShareKind.Compare && facts.Phone == null && facts.Home == null)
        {
            Toast(Loc.T("Press Test under load first: the card puts the phone and home side by side."), Tone.Info);
            return;
        }
        BitmapSource Draw(SharePlace place) => ShareCardImage(facts with { Place = place });
        var image = Draw(SharePlace.None);
        if (image == null) { Toast(Loc.T("Couldn't make the picture. Try again."), false); return; }
        var places = new List<(SharePlace Place, string Text)> { (SharePlace.None, Loc.T("No region")) };
        if (ShareCard.Place(facts with { Place = SharePlace.Region }) != null) places.Add((SharePlace.Region, Loc.T("Region")));
        if (!facts.Hide && facts.City != null && places.Count > 1) places.Add((SharePlace.City, Loc.T("Region and city")));
        DialogImage.Source = image;
        _dialogChoiceChanged = places.Count > 1 ? n => DialogImage.Source = Draw(places[n].Place) ?? DialogImage.Source : null;
        var text = Loc.T("A picture to paste in Discord or Reddit. No IPs, carrier, network, account or server on it.")
            + (facts.Hide ? "\n" + Loc.T("Hide usernames is on: no city and no date.") : "");
        var choices = places.Count > 1 ? places.Select(p => p.Text).ToArray() : null;
        bool ok;
        try { ok = await Ask(Loc.T("Share result"), text, Loc.T("Copy image"), Loc.T("Save PNG…"), choices: choices, image: true); }
        finally { _dialogChoiceChanged = null; }
        var picked = DialogImage.Source as BitmapSource ?? image;
        DialogImage.Source = null;
        if (ok) ShareCopy(picked);
        else if (_dialogCancelClicked) ShareSave(picked);
    }

    void ShareCopy(BitmapSource bmp)
    {
        try
        {
            // The PNG for apps that take it (Discord, browsers), the bitmap for the rest
            var data = new DataObject();
            data.SetImage(bmp);
            data.SetData("PNG", new MemoryStream(ShareCardView.Png(bmp)));
            Clipboard.SetDataObject(data, true);
            Toast(Loc.T("Picture copied. Paste it in Discord or Reddit."), true);
        }
        catch { Toast(Loc.T("Couldn't copy. Try again."), false); }
    }

    void ShareSave(BitmapSource bmp)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = ShareCard.FileName(DateTime.Now), DefaultExt = ".png", Filter = "PNG (*.png)|*.png",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            // By handle (SafeFile), as the snapshot export: Pictures is a folder other programs can change, and a file planted at the
            // offered name (a hard link to a file only admins can change) would otherwise be written through, as admin
            SafeFile.WriteExport(dlg.FileName, ShareCardView.Png(bmp));
            Toast(Loc.T("Picture saved."), true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Couldn't save the share card (" + ex.Message + ").");
            Toast(Loc.T("Couldn't save the picture there. Try another folder."), false);
        }
    }
}
