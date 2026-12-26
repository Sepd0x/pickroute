using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

// How much of the update is downloaded, under the sidebar's Update button, so it is seen on every page (it was only on Connection's
// progress line). It takes the version number's place while the download runs, so nothing in the sidebar moves. And the button's look meanwhile.
public partial class MainWindow
{
    (string Text, Brush Color)? _versionShown;

    void ShowDownloadPercent(int percent)
    {
        if (!_download.Running) return;   // one that came late: the download is over
        _versionShown ??= (VersionText.Text, VersionText.Foreground);
        VersionText.Text = Loc.F("{0} %", percent);
        VersionText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Text");
    }

    void HideDownloadPercent()
    {
        if (_versionShown is not { } was) return;
        (VersionText.Text, VersionText.Foreground) = was;
        _versionShown = null;
    }

    static readonly (DependencyProperty What, string Token)[] UpdatingLook =
        [(Control.ForegroundProperty, "Muted"), (Control.BackgroundProperty, "BtnFill"), (Control.BorderBrushProperty, "LineStrong")];

    /// <summary>
    /// The sidebar's Update button while an update runs. Pressed, it says "Updating…" and already takes no click or key (Busy), so it is not
    /// greyed: its words couldn't be read. Not the one pressed (the band's was): greyed, as any button that can't be used now.
    /// </summary>
    void HoldUpdateButton(bool pressed)
    {
        if (!pressed) { UpdateBtn.IsEnabled = false; return; }
        foreach (var (what, token) in UpdatingLook) UpdateBtn.SetResourceReference(what, token);
        UpdateBtn.Opacity = 1;   // Busy puts back the one it had
    }

    void FreeUpdateButton()
    {
        foreach (var (what, _) in UpdatingLook) UpdateBtn.ClearValue(what);
        UpdateBtn.IsEnabled = true;
    }
}
