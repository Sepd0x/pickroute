using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SRT;

/// <summary>
/// The app's motion in one place: a few short times, one curve to come in (eases out) and one to go (eases in), and nothing that
/// moves when Windows says to show fewer animations (Settings > Accessibility > Visual effects > Animation effects). Nothing waits
/// for an animation: what comes in is there and clickable at once, it only fades up.
/// </summary>
public static class Motion
{
    /// <summary>A toast or a new IP coming in.</summary>
    public const int Enter = 180;
    /// <summary>A dialog's box coming in, and the shade behind it: a little quicker than a toast, it stops you.</summary>
    public const int Dialog = 160, Shade = 120;
    /// <summary>A page coming in: the shortest, it happens on every click of the sidebar.</summary>
    public const int Page = 100;
    /// <summary>Where a page's fade starts: the old page is gone at once and the new one never looks disabled.</summary>
    public const double PageFrom = 0.75;
    /// <summary>Something going away.</summary>
    public const int Exit = 140;
    /// <summary>How far a toast or the new IP rises as it comes in, in px; a dialog rises less.</summary>
    public const double Rise = 8, DialogRise = 6;
    /// <summary>One turn of the activity pill's arrows.</summary>
    public const int Spin = 900;
    /// <summary>A toast moving to its new place when another comes or goes (two can be on screen).</summary>
    public const int Restack = 120;

    /// <summary>Windows' Animation effects (off with "Reduce animations" and in most remote sessions).</summary>
    public static bool On => SystemParameters.ClientAreaAnimation;

    /// <summary>A time as the app uses it: zero when animations are off, so the end state comes at once.</summary>
    public static TimeSpan Time(int ms, bool on) => on ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;

    public static readonly IEasingFunction Out = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    public static readonly IEasingFunction In = Freeze(new CubicEase { EasingMode = EasingMode.EaseIn });
    public static readonly IEasingFunction InOut = Freeze(new SineEase { EasingMode = EasingMode.EaseInOut });

    static IEasingFunction Freeze(EasingFunctionBase e) { e.Freeze(); return e; }

    /// <summary>
    /// Fades an element in from <paramref name="from"/> (and up by <paramref name="rise"/> px). With animations off it is just there.
    /// </summary>
    public static void FadeIn(UIElement el, int ms = Enter, double from = 0, double rise = 0)
    {
        var t = Time(ms, On);
        if (t == TimeSpan.Zero)
        {
            el.BeginAnimation(UIElement.OpacityProperty, null);
            el.Opacity = 1;
            if (el.RenderTransform is TranslateTransform still) still.BeginAnimation(TranslateTransform.YProperty, null);
            return;
        }
        el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(from, 1, t) { EasingFunction = Out });
        if (rise != 0)
        {
            if (el.RenderTransform is not TranslateTransform move) el.RenderTransform = move = new TranslateTransform();
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(rise, 0, t) { EasingFunction = Out });
        }
    }

    /// <summary>
    /// Moves an element from <paramref name="fromY"/> px to where it is now, eased out: a toast going up when a new one comes under
    /// it, or down when the one under it goes. With animations off it is just there.
    /// </summary>
    public static void Slide(UIElement el, double fromY, int ms = Restack)
    {
        if (el.RenderTransform is not TranslateTransform move) el.RenderTransform = move = new TranslateTransform();
        var t = Time(ms, On);
        if (t == TimeSpan.Zero || fromY == 0) { move.BeginAnimation(TranslateTransform.YProperty, null); move.Y = 0; return; }
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, t) { EasingFunction = Out });
    }

    /// <summary>Fades an element out, then <paramref name="done"/> (at once with animations off).</summary>
    public static void FadeOut(UIElement el, Action done, int ms = Exit)
    {
        var t = Time(ms, On);
        if (t == TimeSpan.Zero)
        {
            el.BeginAnimation(UIElement.OpacityProperty, null);
            el.Opacity = 0;
            done();
            return;
        }
        var a = new DoubleAnimation(0, t) { EasingFunction = In };
        a.Completed += (_, _) => done();
        el.BeginAnimation(UIElement.OpacityProperty, a);
    }

    /// <summary>
    /// A brush that holds <paramref name="from"/> for <paramref name="holdMs"/>, then turns into <paramref name="to"/> over
    /// <paramref name="fadeMs"/>: the new IP's green going back to the text colour instead of jumping. Held, not faded, with animations off.
    /// </summary>
    public static SolidColorBrush Settle(Color from, Color to, int holdMs, int fadeMs)
    {
        var b = new SolidColorBrush(from);
        if (!On) return b;
        b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(from, to, TimeSpan.FromMilliseconds(fadeMs))
        { BeginTime = TimeSpan.FromMilliseconds(holdMs), EasingFunction = InOut, FillBehavior = FillBehavior.HoldEnd });
        return b;
    }
}
