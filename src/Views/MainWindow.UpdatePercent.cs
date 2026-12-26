using System.Windows.Media;
using SRT.Core;

namespace SRT;

// How much of the update is downloaded, under the sidebar's Update button, so it is seen on every page (it was only on Connection's
// progress line). It takes the version number's place while the download runs, so nothing in the sidebar moves.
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
}
