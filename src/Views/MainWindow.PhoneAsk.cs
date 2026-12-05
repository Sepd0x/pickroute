using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SRT.Core;

namespace SRT;

// "Did it work with your phone?" (1.2.0): one line, never a pop-up, at the end of Phone setup (ready, or stuck on a step for a while)
// and on Connection once the phone's connection is checked. Only with the usage stats on, once per phone and way of connecting; the
// line says what goes before anything does (PhoneAsk.Preview), and Yes or No sends it (Telemetry.SendPhone, no ID, no country).
public partial class MainWindow
{
    /// <summary>Demo only (development build): the line on screen with a made-up phone, for the captures. <paramref name="where"/>: setup or net.</summary>
    partial void DemoPhoneAsk(string where, ref bool statsOn, ref bool up, ref PhoneFacts facts);

    /// <summary>The phone each line was answered for in this opening (null = not yet), so a redraw every 2 s keeps the thanks on screen.</summary>
    string _askSetupDone, _askNetDone;

    /// <summary>Phone setup's line: every step green, or the same step red for PhoneAsk.StuckSeconds. With No, the step it was at goes too.</summary>
    void ShowSetupAsk(PhoneSetupState st, IReadOnlyList<PhoneSetup.SetupItem> steps, PhoneSetup.SetupItem now, int seconds)
    {
        if (_askSetupDone != null) return;   // answered in this opening: the thanks stays until it closes
        var statsOn = Telemetry.Running && !_demo;
        var up = true;
        var facts = PhoneAsk.Facts(st.Iphone, st.Hotspot || PhoneSetup.HotspotPending(st), _phone, st.Usb.Vendor);
        DemoPhoneAsk("setup", ref statsOn, ref up, ref facts);
        var stepKey = PhoneSetup.CountKey(steps, st);
        var stepTitle = now?.Title;
        // Every step green is not yet "it worked": only once the app has checked the phone's connection (the same as Connection's line)
        var worked = now == null && !_s.NoPhone && _last?.Egress != null;
        if (!PhoneAsk.Due(statsOn, facts, Telemetry.PhonesAsked(), worked, now == null ? 0 : seconds))
        {
            SetupAsk.Visibility = Visibility.Collapsed;
            return;
        }
        // Built again only when the phone or the step changed (the panel redraws every 2 s)
        var sig = facts.Key + "|" + stepKey;
        if (SetupAsk.Tag as string == sig && SetupAsk.Visibility == Visibility.Visible) return;
        SetupAsk.Tag = sig;
        SetupAsk.Content = AskRow(facts, stepTitle, stepKey, SetupAsk, done => _askSetupDone = done);
        SetupAsk.Visibility = Visibility.Visible;
    }

    /// <summary>Phone setup was opened again: a line answered last time is gone, and an unanswered one can come back.</summary>
    void ResetSetupAsk()
    {
        _askSetupDone = null;
        SetupAsk.Tag = null;
        SetupAsk.Visibility = Visibility.Collapsed;
    }

    /// <summary>Connection's line, under Phone: the phone's connection is checked (Status can be Protected), so it worked.</summary>
    void UpdateNetAsk()
    {
        if (_askNetDone != null) return;
        var statsOn = Telemetry.Running && !_demo;
        var iphone = _iphone && _phone?.Ready != true;
        var facts = PhoneAsk.Facts(iphone, PhoneLink.IsHotspot(_s.EgressSsid, PhoneLink.Exit(_last)?.IsWifi), _phone, _setupState?.Usb.Vendor);
        var up = !_s.NoPhone && _last?.Egress != null;
        DemoPhoneAsk("net", ref statsOn, ref up, ref facts);
        if (!up || !PhoneAsk.Due(statsOn, facts, Telemetry.PhonesAsked(), true, 0))
        {
            NetAsk.Visibility = Visibility.Collapsed;
            return;
        }
        if (NetAsk.Tag as string == facts.Key && NetAsk.Visibility == Visibility.Visible) return;
        NetAsk.Tag = facts.Key;
        NetAsk.Content = AskRow(facts, null, "done", NetAsk, done => _askNetDone = done);
        NetAsk.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// The line: the question with Yes, No and Not now, and under it exactly what goes. An answer is sent once and the line says
    /// thanks; Not now only stops the asking for this phone. Nothing is sent before a button is pressed.
    /// </summary>
    FrameworkElement AskRow(PhoneFacts facts, string stepTitle, string stepKey, ContentControl host, Action<string> answered)
    {
        var root = new Border { BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 0) };
        var stack = new StackPanel();
        var top = new DockPanel { LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(buttons, Dock.Right);
        Button Make(string text, string style)
        {
            var b = new Button { Content = text, Height = 26, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(6, 0, 0, 0), MinWidth = 52 };
            if (style != null) b.Style = (Style)FindResource(style);
            return b;
        }
        var yes = Make(Loc.T("Yes"), null);
        var no = Make(Loc.T("No"), null);
        var later = Make(Loc.T("Not now"), "LinkBtn");
        // Not now defers, it isn't a third answer: quieter than Yes and No
        later.Margin = new Thickness(4, 0, -8, 0);
        later.Foreground = Ui.Faint;
        later.FontSize = 12;
        buttons.Children.Add(yes);
        buttons.Children.Add(no);
        buttons.Children.Add(later);
        top.Children.Add(buttons);
        top.Children.Add(new TextBlock { Text = Loc.T(Texts.AskQuestion), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        stack.Children.Add(top);
        var what = new TextBlock { Text = PhoneAsk.Preview(facts, stepTitle), FontSize = 12, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        stack.Children.Add(what);
        root.Child = stack;

        async void Answer(bool ok)
        {
            yes.IsEnabled = no.IsEnabled = later.IsEnabled = false;
            if (_demo) { Done(Loc.T(Texts.AskThanks)); return; }
            var sent = await Telemetry.SendPhone(facts, ok, stepKey);
            if (sent)
            {
                Telemetry.PhoneAskedFor(facts, ok);
                Log.Info($"Did Pickroute work with your phone? {(ok ? "Yes" : "No")} sent ({facts.Os}, {facts.Link}{(ok ? "" : ", step " + PhoneAsk.StepOf(false, stepKey))}).");
            }
            Done(Loc.T(sent ? Texts.AskThanks : Texts.AskNotSent));
        }
        async void Done(string text)
        {
            answered(facts.Key);
            top.Children.Clear();
            top.Children.Add(new TextBlock { Text = text, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap });
            stack.Children.Remove(what);
            // The thanks stays a moment, then the line goes (the other place's line goes too: it reads the same list)
            await Task.Delay(2500);
            if (host.Content == root) host.Visibility = Visibility.Collapsed;
            UpdateNetAsk();
        }
        yes.Click += (_, _) => Answer(true);
        no.Click += (_, _) => Answer(false);
        later.Click += (_, _) =>
        {
            if (!_demo) Telemetry.PhoneAskedFor(facts);
            answered(facts.Key);
            host.Visibility = Visibility.Collapsed;
        };
        return root;
    }
}
