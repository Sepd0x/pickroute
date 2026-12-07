using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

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
    /// <summary>A dialog and the notice center's list going away: shorter than a toast's exit, you are already on to the next thing.</summary>
    public const int DialogOut = 120, BellOut = 100;
    /// <summary>A toast's ×2 fading in once its box has made the whole room for it.</summary>
    public const int CountIn = 80;

    /// <summary>Windows' Animation effects (off with "Reduce animations" and in most remote sessions).</summary>
    public static bool On => Forced ?? SystemParameters.ClientAreaAnimation;

    /// <summary>Only for the tests: animations on or off whatever Windows says (null: as Windows says).</summary>
    public static bool? Forced { get; set; }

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

    /// <summary>
    /// An element that grows wider (a toast making room for its ×2) eases from <paramref name="from"/> to <paramref name="to"/> px
    /// in <paramref name="ms"/>, then takes its own width again and <paramref name="then"/> runs (what waits for the room). With
    /// animations off it is just there and <paramref name="then"/> runs at once.
    /// </summary>
    public static void Widen(FrameworkElement el, double from, double to, int ms = Restack, Action then = null)
    {
        var t = Time(ms, On);
        if (t == TimeSpan.Zero) { el.BeginAnimation(FrameworkElement.WidthProperty, null); then?.Invoke(); return; }
        var a = new DoubleAnimation(from, to, t) { EasingFunction = Out };
        a.Completed += (_, _) => { el.BeginAnimation(FrameworkElement.WidthProperty, null); then?.Invoke(); };   // back to its own width (a new text may differ)
        el.BeginAnimation(FrameworkElement.WidthProperty, a);
    }

    /// <summary>
    /// <paramref name="box"/> grows from <paramref name="from"/> to <paramref name="to"/> px (<see cref="Widen"/>) to make room for
    /// <paramref name="waits"/>, which stays unseen on the way (it showed cut in half) and fades in once the room is whole, unless
    /// <paramref name="still"/> says something else took the box meanwhile. With animations off both are just there.
    /// </summary>
    public static void MakeRoom(FrameworkElement box, UIElement waits, double from, double to, Func<bool> still = null)
    {
        if (!On) { Widen(box, from, to); Show(waits); return; }
        waits.BeginAnimation(UIElement.OpacityProperty, null);
        waits.Opacity = 0;
        Widen(box, from, to, then: () => { if (still?.Invoke() != false) FadeIn(waits, CountIn); });
    }

    /// <summary>An element just there at full opacity, whatever was fading it.</summary>
    public static void Show(UIElement el)
    {
        el.BeginAnimation(UIElement.OpacityProperty, null);
        el.Opacity = 1;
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
    /// A picture of <paramref name="what"/> as it is now, drawn over <paramref name="root"/> at <paramref name="at"/> (root's
    /// coordinates) and faded out in <paramref name="ms"/>: a dialog or a popup that is already gone (closed at once, so nothing
    /// that asks "is it open?" waits) still leaves softly. It takes no clicks. Returns what takes it away at once (a new dialog
    /// coming in), or null with animations off or nothing to draw. Once gone (faded out or taken away) the returned action no longer
    /// holds the picture: a caller that keeps it until the next dialog doesn't keep the last dialog's image in memory.
    /// </summary>
    public static Action Ghost(UIElement root, FrameworkElement what, Rect at, int ms)
    {
        if (!On || root == null || what == null || AdornerLayer.GetAdornerLayer(root) is not { } layer || Picture(what) is not { } bmp) return null;
        var ghost = new GhostAdorner(root, bmp, at);
        layer.Add(ghost);
        void Remove()
        {
            if (ghost is not { } g) return;
            ghost = null;   // the picture goes with the adorner: nothing here holds it any more
            g.BeginAnimation(UIElement.OpacityProperty, null);
            layer.Remove(g);
        }
        FadeOut(ghost, Remove, ms);
        return Remove;
    }

    /// <summary>
    /// The same picture, but put in <paramref name="what"/>'s own panel just under it (and under what comes after it there): a toast
    /// leaving where another one slides in fades under the one coming, not over it.
    /// </summary>
    public static void GhostUnder(FrameworkElement what, int ms)
    {
        if (!On || what == null || VisualTreeHelper.GetParent(what) is not System.Windows.Controls.Panel panel || Picture(what) is not { } bmp) return;
        // the same size, alignment, margin and slide as the element: the picture lands exactly where it is
        var move = what.RenderTransform is TranslateTransform t ? new TranslateTransform(t.X, t.Y) : null;
        var img = new System.Windows.Controls.Image
        {
            Source = bmp, Width = what.ActualWidth, Height = what.ActualHeight, Stretch = Stretch.Fill, IsHitTestVisible = false, Focusable = false,
            HorizontalAlignment = what.HorizontalAlignment, VerticalAlignment = what.VerticalAlignment, Margin = what.Margin, RenderTransform = move ?? Transform.Identity,
        };
        System.Windows.Controls.Grid.SetRow(img, System.Windows.Controls.Grid.GetRow(what));
        System.Windows.Controls.Grid.SetRowSpan(img, System.Windows.Controls.Grid.GetRowSpan(what));
        System.Windows.Controls.Grid.SetColumn(img, System.Windows.Controls.Grid.GetColumn(what));
        System.Windows.Controls.Grid.SetColumnSpan(img, System.Windows.Controls.Grid.GetColumnSpan(what));
        panel.Children.Insert(panel.Children.IndexOf(what), img);
        FadeOut(img, () => panel.Children.Remove(img), ms);
    }

    /// <summary>A picture of the element as it is drawn now, at the screen's scale; null when it has no size.</summary>
    static RenderTargetBitmap Picture(FrameworkElement what)
    {
        var w = what.ActualWidth; var h = what.ActualHeight;
        if (w < 1 || h < 1) return null;
        var dpi = VisualTreeHelper.GetDpi(what);
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(w * dpi.DpiScaleX), (int)Math.Ceiling(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        // the brush draws the element where it sits in its parent (its margin and place included): the box starts at that offset
        var o = VisualTreeHelper.GetOffset(what);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
            dc.DrawRectangle(new VisualBrush(what) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(o.X, o.Y, w, h), Stretch = Stretch.Fill }, null, new Rect(0, 0, w, h));
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    sealed class GhostAdorner : Adorner
    {
        readonly ImageSource _picture;
        readonly Rect _at;

        public GhostAdorner(UIElement root, ImageSource picture, Rect at) : base(root)
        {
            _picture = picture;
            _at = at;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc) => dc.DrawImage(_picture, _at);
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
