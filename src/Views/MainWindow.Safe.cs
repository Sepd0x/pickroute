using System.Windows;
using System.Windows.Input;
using SRT.Core;

namespace SRT;

// The first start's "How Pickroute works" page (SafePane, the answer to "is it safe?"): admin and the firewall in plain words, what the app changes and how it
// goes, and Check this file, right after the Yes to Windows' admin question. The same facts as Settings > About (the page says
// where they live). Once, before the doors, only on a new install; Continue (or Esc) opens the doors.
public partial class MainWindow
{
    /// <summary>
    /// The page opens at this start: the doors are due (a new install: no tour or doors seen, no phone ever checked on this PC, not
    /// the demo, not the recording build) and the page was never shown. Someone updating has seen the doors or used a phone, so it
    /// never shows to them: they already know the app, and About has the same lines.
    /// </summary>
    public static bool SafeDue(bool safeSeen, bool doorsDue) => doorsDue && !safeSeen;

    /// <summary>The first start's page before the doors: the safety page while it is due, else the doors.</summary>
    void OpenFirstStart()
    {
        if (SafeDue(_s.SafeSeen, _doorsDue)) OpenSafe();
        else OpenDoors();
    }

    void OpenSafe()
    {
        if (!_demo)
        {
            // Seen when it opens, as the doors: closing the app half way doesn't bring it back (the doors still come at the next start)
            _s.SafeSeen = true;
            try { SaveSettings(); } catch (Exception ex) { Log.Warn("Couldn't save that the safety page was seen: " + ex.Message); }
            Telemetry.Count("tour_safe_shown");
        }
        SafeFileResult.Visibility = SafeReleaseLink.Visibility = Visibility.Collapsed;
        SafePane.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() => SafeContinueBtn.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Continue: the page closes and the doors open in its place (the shade stays, so it reads as one step).</summary>
    void SafeContinue_Click(object sender, RoutedEventArgs e)
    {
        if (SafePane.Visibility != Visibility.Visible) return;
        SafePane.Visibility = Visibility.Collapsed;
        OpenDoors();
    }

    void SafeCheckFile_Click(object sender, RoutedEventArgs e)
    {
        if (!_demo) Telemetry.Count("tour_safe_check");
        CheckThisFile(SafeCheckFileBtn, SafeFileResult, SafeReleaseLink);
    }

    /// <summary>Esc is Continue while the safety page is open; no other key is its.</summary>
    public static bool SafeEsc(bool safeOpen, Key key) => safeOpen && key == Key.Escape;

    bool SafeKey(Key key)
    {
        if (!SafeEsc(SafePane.Visibility == Visibility.Visible, key)) return false;
        SafeContinue_Click(this, null);
        return true;
    }
}
