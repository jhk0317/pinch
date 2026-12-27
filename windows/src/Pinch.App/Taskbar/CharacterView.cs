using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Pinch.Core;

namespace Pinch.App.Taskbar;

/// <summary>One character in the taskbar widget with its badge or pixel "!", and its tool's usage beside it.</summary>
public sealed class CharacterView : StackPanel
{
    static readonly SolidColorBrush BadgeRed = WidgetView.Frozen(Color.FromRgb(0xFF, 0x3B, 0x30));
    static readonly SolidColorBrush BangRed = WidgetView.Frozen(Color.FromRgb(0xE5, 0x48, 0x4D));
    /// <summary>The worried "!" in art pixels, top to bottom (the Mac's <c>bang</c>).</summary>
    static readonly string[] Bang = ["X", "X", "X", ".", "X"];

    readonly CharacterLook look;
    readonly Grid slot = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Image sprite = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
    readonly Canvas marks = new();
    readonly ContentControl usageHost = new() { Margin = new Thickness(WidgetLayout.Gap, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Focusable = false };
    readonly TranslateTransform shakeOffset = new();
    SizeD spriteSize = WidgetLayout.ClawdSize;
    int slotBadge;
    bool slotBang;

    public Agent Agent { get; }
    /// <summary>The character's slot, for where the overlay starts its leap.</summary>
    public FrameworkElement Slot => slot;
    public double SlotWidth => slot.Width;

    public CharacterView(Agent agent)
    {
        Agent = agent;
        look = CharacterLook.Of(agent);
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        RenderOptions.SetBitmapScalingMode(sprite, BitmapScalingMode.NearestNeighbor);
        sprite.RenderTransform = shakeOffset;
        sprite.Margin = new Thickness(0, 0, 0, 2);
        slot.Children.Add(sprite);
        slot.Children.Add(marks);
        Children.Add(slot);
        Children.Add(usageHost);
    }

    double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        SizeSprite();
    }

    public void SetSprite(BitmapSource frame)
    {
        if (ReferenceEquals(sprite.Source, frame)) return;
        sprite.Source = frame;
        SizeSprite();
    }

    /// <summary>A whole number of physical pixels per art pixel, so the character stays crisp at every display scale; the slot grows with it.</summary>
    void SizeSprite()
    {
        if (sprite.Source is not BitmapSource source) return;
        spriteSize = look.Taskbar(source.PixelWidth, source.PixelHeight, Scale);
        sprite.Width = spriteSize.Width;
        sprite.Height = spriteSize.Height;
        slot.Height = WidgetLayout.SlotHeight(spriteSize.Height);
        SetSlotWidth();
    }

    void SetSlotWidth() => slot.Width = WidgetLayout.ClawdSlotWidth(slotBadge > 0, slotBang, spriteSize.Width, look.BadgeRoom);

    /// <summary>The slot keeps its width while the character is out (Mac: the menu-bar spot is left empty).</summary>
    public void SetSlot(int badge, bool broken, bool spriteHidden)
    {
        sprite.Visibility = spriteHidden ? Visibility.Hidden : Visibility.Visible;
        slotBadge = badge;
        slotBang = badge == 0 && broken;
        SetSlotWidth();
        marks.Children.Clear();
        if (badge > 0)
        {
            const double diameter = 16;
            var text = badge > 9 ? "9+" : badge.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var circle = new Grid { Width = diameter, Height = diameter };
            circle.Children.Add(new Ellipse { Fill = BadgeRed });
            circle.Children.Add(new TextBlock
            {
                Text = text, Foreground = Brushes.White, FontFamily = WidgetView.Font, FontWeight = FontWeights.Bold, FontSize = text.Length > 1 ? 9.5 : 11,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            });
            Canvas.SetLeft(circle, slot.Width - diameter);
            Canvas.SetTop(circle, 0);
            marks.Children.Add(circle);
        }
        else if (slotBang)
        {
            const double unit = 2;
            for (var i = 0; i < Bang.Length; i++)
            {
                if (Bang[i] != "X") continue;
                var dot = new Rectangle { Width = unit, Height = unit, Fill = BangRed };
                Canvas.SetLeft(dot, slot.Width - 2 * unit);
                Canvas.SetTop(dot, 2 + i * unit);
                marks.Children.Add(dot);
            }
        }
    }

    /// <summary>A short shiver when the hooks first break, so the change is noticed (the Mac's values, scaled to 2-DIP art pixels).</summary>
    public void Shake()
    {
        var animation = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(0.9) };
        double[] values = [0, 2.7, -2.7, 2.7, -2.7, 2, -2, 1.3, 0];
        for (var i = 0; i < values.Length; i++)
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(values[i], KeyTime.FromPercent(i / (double)(values.Length - 1))));
        shakeOffset.BeginAnimation(TranslateTransform.XProperty, animation);
    }

    /// <summary>Shows the usage in the form that fits, or nothing (the character alone).</summary>
    public void SetUsage(UIElement? content) => usageHost.Content = content;

    /// <summary>Its place in the row: room before a second character, and none kept for missing usage in between.</summary>
    public void Place(bool first, bool last)
    {
        Margin = new Thickness(first ? 0 : WidgetLayout.PairGap, 0, 0, 0);
        usageHost.Visibility = usageHost.Content is null && !last ? Visibility.Collapsed : Visibility.Visible;
    }
}
