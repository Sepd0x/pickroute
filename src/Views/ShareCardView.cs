using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SRT.Core;

namespace SRT;

/// <summary>
/// The share card drawn in WPF (<see cref="ShareCard"/> has its words), 1200 by 630, saved at 2x. Made to read at Discord's 400 px
/// preview: the headline on one line (it shrinks to fit a longer language), the two pings in 84 px, home in Info and the phone in
/// Text (never green: green is only the headline's "New IP got in."), the difference next to the phone's ping, the honest line under
/// them, then the logo, the name, the site and what the app is, and "No IPs or names on this card". Colours and fonts come from
/// Theme.xaml; the fallbacks are the same values, for a card drawn without the app's resources (tests, captures).
/// </summary>
public static class ShareCardView
{
    sealed class Kit
    {
        public Brush Bg, Line, LineStrong, Text, Muted, Faint, Info, Good, Accent, Top;
        public FontFamily Ui, Display, Numbers;
    }

    public static FrameworkElement Visual(ShareCardText t, ImageSource logo, ResourceDictionary res = null)
    {
        res ??= Application.Current?.Resources;
        Brush B(string key, uint rgb)
        {
            if (res?[key] is Brush b) return b;
            var s = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            s.Freeze();
            return s;
        }
        FontFamily F(string key, string fallback) => res?[key] as FontFamily ?? new FontFamily(fallback);
        var k = new Kit
        {
            Bg = B("Bg", 0x0B0B0C), Line = B("Line", 0x1E1E20), LineStrong = B("LineStrong", 0x2E2E31), Text = B("Text", 0xEDEDEF),
            Muted = B("Muted", 0xA9ABB1), Faint = B("Faint", 0x8D9096), Info = B("Info", 0xCFD1D6), Good = B("Good", 0x46C58A), Accent = B("Accent", 0x5BA8F0),
            Top = res?["TopLine"] as Brush ?? new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(0x3B, 0xB4, 0xE5), 0), new(Color.FromRgb(0xC6, 0x4F, 0xC6), 0.88), new(Color.FromRgb(0xD8, 0xE0, 0x3A), 1),
            }, 0),
            Ui = F("UiFont", "Segoe UI Variable Text, Segoe UI"), Display = F("DisplayFont", "Segoe UI Variable Display, Segoe UI"),
            Numbers = F("Numbers", "Bahnschrift, Segoe UI Variable Display, Segoe UI"),
        };
        var root = new Grid { Width = ShareCard.Width, Height = ShareCard.Height, Background = k.Bg, ClipToBounds = true };
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        root.Children.Add(new Border { Height = 4, VerticalAlignment = VerticalAlignment.Top, Background = k.Top });
        root.Children.Add(Body(t, k));
        root.Children.Add(Footer(t, k, logo));
        return root;
    }

    static TextBlock T(string text, Kit k, double size, Brush brush, FontFamily font = null, FontWeight? weight = null) => new()
    {
        Text = text ?? "", FontSize = size, Foreground = brush, FontFamily = font ?? k.Ui, FontWeight = weight ?? FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>The kicker, the headline, the chips, the two pings and the honest line, between the top and the footer's line.</summary>
    static FrameworkElement Body(ShareCardText t, Kit k)
    {
        var s = new StackPanel { Margin = new Thickness(64, t.HasNumbers ? 62 : 24, 64, 0), VerticalAlignment = t.HasNumbers ? VerticalAlignment.Top : VerticalAlignment.Center };
        var area = new Grid { Height = ShareCard.Height - FooterHeight, VerticalAlignment = VerticalAlignment.Top };
        area.Children.Add(s);
        s.Children.Add(T(t.Kicker.ToUpper(Loc.Culture), k, 17, k.Faint, null, FontWeights.SemiBold));

        // One line, shrunk to fit: a second sentence in Good ("New IP got in.")
        var head = new TextBlock { FontSize = t.HasNumbers ? 60 : 72, FontFamily = k.Display, FontWeight = FontWeights.SemiBold, Foreground = k.Text, TextWrapping = TextWrapping.NoWrap };
        head.Inlines.Add(new Run(t.Headline));
        if (!string.IsNullOrEmpty(t.HeadlineGood)) head.Inlines.Add(new Run(" " + t.HeadlineGood) { Foreground = k.Good });
        s.Children.Add(new Viewbox
        {
            Child = head, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = ShareCard.Width - 128, Margin = new Thickness(0, 6, 0, 0),
        });

        if (t.Chips.Count > 0)
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
            foreach (var c in t.Chips)
                chips.Children.Add(new Border
                {
                    BorderBrush = k.LineStrong, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 6, 16, 8),
                    Margin = new Thickness(0, 0, 10, 0), Child = T(c, k, 20, k.Info),
                });
            s.Children.Add(chips);
        }

        if (t.HasNumbers)
        {
            var g = new Grid { Margin = new Thickness(0, 34, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(Side(t.Home, null, k, k.Info, 0));
            g.Children.Add(Side(t.Phone, t.Diff, k, k.Text, 2));
            // a longer language shrinks the row rather than cutting it
            s.Children.Add(new Viewbox { Child = g, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = ShareCard.Width - 128 });
        }

        var note = T(t.Note, k, 20, k.Muted);
        note.Margin = new Thickness(0, t.HasNumbers ? 22 : 18, 0, 0);
        note.LineHeight = 27;
        note.MaxWidth = ShareCard.Width - 128;
        note.HorizontalAlignment = HorizontalAlignment.Left;
        s.Children.Add(note);
        return area;
    }

    /// <summary>One side: its name, the ping in 84 px (the phone's difference to home beside it) and jitter, loss and bufferbloat under it.</summary>
    static FrameworkElement Side(ShareColumn c, string diff, Kit k, Brush num, int col)
    {
        var p = new StackPanel();
        p.Children.Add(T(c.Label.ToUpper(Loc.Culture), k, 22, k.Faint, null, FontWeights.SemiBold));
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var big = T(c.Ping, k, 84, num, k.Numbers, FontWeights.SemiBold);
        big.TextWrapping = TextWrapping.NoWrap;
        big.LineHeight = 92;
        big.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        line.Children.Add(big);
        if (diff != null)
        {
            var d = T(diff, k, 22, k.Muted);
            d.TextWrapping = TextWrapping.NoWrap;
            d.VerticalAlignment = VerticalAlignment.Bottom;
            d.Margin = new Thickness(16, 0, 0, 16);
            line.Children.Add(d);
        }
        p.Children.Add(line);
        var detail = T(c.Detail, k, 24, k.Muted);
        detail.TextWrapping = TextWrapping.NoWrap;
        p.Children.Add(detail);
        Grid.SetColumn(p, col);
        return p;
    }

    const double FooterHeight = 118;

    /// <summary>The footer under a Line: the logo, Pickroute and the site, what the app is; on the right, no IPs or names (and the date).</summary>
    static FrameworkElement Footer(ShareCardText t, Kit k, ImageSource logo)
    {
        var zone = new Border
        {
            Height = FooterHeight, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(64, 0, 64, 0),
            BorderBrush = k.Line, BorderThickness = new Thickness(0, 1, 0, 0),
        };
        var g = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (logo != null) g.Children.Add(new Image { Source = logo, Width = 52, Height = 52, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { FontFamily = k.Display, FontSize = 28, FontWeight = FontWeights.SemiBold, Foreground = k.Text };
        name.Inlines.Add(new Run("Pickroute"));
        name.Inlines.Add(new Run("   " + t.Site) { FontFamily = k.Ui, FontSize = 22, FontWeight = FontWeights.Normal, Foreground = k.Accent });
        words.Children.Add(name);
        words.Children.Add(T(t.Tagline, k, 18, k.Faint));
        Grid.SetColumn(words, 1);
        g.Children.Add(words);
        var foot = T(t.Footer, k, 18, k.Faint);
        foot.TextWrapping = TextWrapping.NoWrap;
        foot.VerticalAlignment = VerticalAlignment.Bottom;
        foot.Margin = new Thickness(24, 0, 0, 3);
        Grid.SetColumn(foot, 2);
        g.Children.Add(foot);
        zone.Child = g;
        return zone;
    }

    /// <summary>The card as pixels, <paramref name="scale"/> times 1200 by 630 (2: 2400 by 1260).</summary>
    public static BitmapSource Render(FrameworkElement card, double scale = 2)
    {
        card.Measure(new Size(ShareCard.Width, ShareCard.Height));
        card.Arrange(new Rect(0, 0, ShareCard.Width, ShareCard.Height));
        card.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)(ShareCard.Width * scale), (int)(ShareCard.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(card);
        bmp.Freeze();
        return bmp;
    }

    public static byte[] Png(BitmapSource bmp)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}
