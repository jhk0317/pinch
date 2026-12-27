using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Pinch.Core;

namespace Pinch.App.Overlay;

/// <summary>
/// The on-screen character: a stage frame drawn crisp (whole physical pixels per art pixel) with its anchor at the
/// body's bottom centre, so every position in <see cref="TaskbarGeometry"/> means "where Clawd stands". Runs a
/// <see cref="MotionPhase"/> (position and squash/stretch), the bow's tilt and the dance's wiggle, a fade, and the
/// settle that eases a bounce back to rest under the pointer.
/// </summary>
public sealed class ClawdSprite
{
    readonly ScaleTransform phaseScale = new();
    readonly ScaleTransform performScale = new();
    readonly RotateTransform rotate = new();
    readonly TranslateTransform translate = new();
    readonly Skin skin;
    readonly double artPixel;
    double anchorX, anchorY;
    int run;
    Action? pending;

    public Image Image { get; } = new() { Stretch = Stretch.Fill };

    /// <param name="artPixel">DIPs per art pixel on screen (<see cref="CharacterLook.LandedPixel"/>).</param>
    public ClawdSprite(Skin skin, double artPixel)
    {
        this.skin = skin;
        this.artPixel = artPixel;
        RenderOptions.SetBitmapScalingMode(Image, BitmapScalingMode.NearestNeighbor);
        var group = new TransformGroup();
        group.Children.Add(phaseScale);
        group.Children.Add(performScale);
        group.Children.Add(rotate);
        group.Children.Add(translate);
        Image.RenderTransform = group;
        Image.IsHitTestVisible = false;
    }

    /// <summary>Sizes the stage for the display scale: the DIPs per art pixel, rounded to whole physical pixels.</summary>
    public void Layout(double dpiScale)
    {
        var pixel = SpritePixel.Physical(artPixel, dpiScale) / dpiScale;
        Image.Width = skin.StageWidth * pixel;
        Image.Height = skin.StageHeight * pixel;
        var (ox, oy) = skin.BodyOrigin;
        anchorX = (ox + skin.Width / 2.0) * pixel;
        anchorY = (oy + skin.Height) * pixel;
        foreach (var t in new[] { phaseScale, performScale })
        {
            t.CenterX = anchorX;
            t.CenterY = anchorY;
        }
        rotate.CenterX = anchorX;
        rotate.CenterY = anchorY;
    }

    public PointD Position => new(translate.X + anchorX, translate.Y + anchorY);

    /// <summary>Puts the sprite somewhere at once, ending any motion (its completion does not run).</summary>
    public void Set(PointD position, SizeD scale)
    {
        run++;
        pending = null;
        Stop(translate, TranslateTransform.XProperty, position.X - anchorX);
        Stop(translate, TranslateTransform.YProperty, position.Y - anchorY);
        Stop(phaseScale, ScaleTransform.ScaleXProperty, scale.Width);
        Stop(phaseScale, ScaleTransform.ScaleYProperty, scale.Height);
        EndPerformance();
    }

    public double Opacity
    {
        get => Image.Opacity;
        set
        {
            Image.BeginAnimation(UIElement.OpacityProperty, null);
            Image.Opacity = value;
        }
    }

    public bool IsMoving => pending is not null;

    /// <summary>Runs a phase; the completion runs when it ends, or at once if <see cref="Settle"/> cuts it short.</summary>
    public void Run(MotionPhase phase, Action completion)
    {
        var token = ++run;
        pending = completion;
        var duration = TimeSpan.FromSeconds(phase.Duration);
        DoubleAnimationUsingKeyFrames Track(Func<int, double> value)
        {
            var animation = new DoubleAnimationUsingKeyFrames { Duration = duration, FillBehavior = FillBehavior.HoldEnd };
            for (var i = 0; i < phase.KeyTimes.Length; i++)
            {
                var time = KeyTime.FromPercent(Math.Clamp(phase.KeyTimes[i], 0, 1));
                if (i == 0) animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(value(i), time));
                else
                {
                    var b = phase.Timing[Math.Min(i - 1, phase.Timing.Length - 1)];
                    animation.KeyFrames.Add(new SplineDoubleKeyFrame(value(i), time, new KeySpline(b.X1, b.Y1, b.X2, b.Y2)));
                }
            }
            return animation;
        }
        var x = Track(i => phase.Positions[i].X - anchorX);
        x.Completed += (_, _) =>
        {
            if (token != run) return;
            Finish(phase);
            var done = pending;
            pending = null;
            done?.Invoke();
        };
        translate.BeginAnimation(TranslateTransform.XProperty, x);
        translate.BeginAnimation(TranslateTransform.YProperty, Track(i => phase.Positions[i].Y - anchorY));
        phaseScale.BeginAnimation(ScaleTransform.ScaleXProperty, Track(i => phase.Scales[i].Width));
        phaseScale.BeginAnimation(ScaleTransform.ScaleYProperty, Track(i => phase.Scales[i].Height));
    }

    void Finish(MotionPhase phase)
    {
        Stop(translate, TranslateTransform.XProperty, phase.FinalPosition.X - anchorX);
        Stop(translate, TranslateTransform.YProperty, phase.FinalPosition.Y - anchorY);
        Stop(phaseScale, ScaleTransform.ScaleXProperty, phase.FinalScale.Width);
        Stop(phaseScale, ScaleTransform.ScaleYProperty, phase.FinalScale.Height);
    }

    /// <summary>
    /// Eases from wherever the running bounce is back to the resting spot instead of freezing it there; the
    /// bounce's completion runs now, so whatever waited on it moves on.
    /// </summary>
    public void Settle(PointD rest)
    {
        if (pending is null) return;
        var done = pending;
        pending = null;
        run++;
        var duration = TimeSpan.FromSeconds(MotionPhases.SettleDuration);
        void Ease(Animatable target, DependencyProperty property, double to)
        {
            var from = (double)target.GetValue(property);
            target.BeginAnimation(property, null);
            target.SetValue(property, to);
            target.BeginAnimation(property, new DoubleAnimation(from, to, duration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        }
        Ease(translate, TranslateTransform.XProperty, rest.X - anchorX);
        Ease(translate, TranslateTransform.YProperty, rest.Y - anchorY);
        Ease(phaseScale, ScaleTransform.ScaleXProperty, 1);
        Ease(phaseScale, ScaleTransform.ScaleYProperty, 1);
        done();
    }

    public void Fade(double to, Action completion)
    {
        var token = ++run;
        var animation = new DoubleAnimation(Image.Opacity, to, TimeSpan.FromSeconds(MotionPhases.FadeDuration)) { FillBehavior = FillBehavior.Stop };
        Image.Opacity = to;
        animation.Completed += (_, _) =>
        {
            if (token == run) completion();
        };
        Image.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    /// <summary>The bow from the mockup: tip forward 14° and squash a little, hold, straighten (1.1 s).</summary>
    public void Bow()
    {
        var duration = TimeSpan.FromSeconds(1.1);
        var ease = new KeySpline(0.42, 0, 0.58, 1);
        DoubleAnimationUsingKeyFrames Track(double rest, double tipped)
        {
            var a = new DoubleAnimationUsingKeyFrames { Duration = duration, FillBehavior = FillBehavior.Stop };
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(rest, KeyTime.FromPercent(0)));
            a.KeyFrames.Add(new SplineDoubleKeyFrame(tipped, KeyTime.FromPercent(0.35), ease));
            a.KeyFrames.Add(new LinearDoubleKeyFrame(tipped, KeyTime.FromPercent(0.7)));
            a.KeyFrames.Add(new SplineDoubleKeyFrame(rest, KeyTime.FromPercent(1), ease));
            return a;
        }
        rotate.BeginAnimation(RotateTransform.AngleProperty, Track(0, 14));
        performScale.BeginAnimation(ScaleTransform.ScaleXProperty, Track(1, 1.02));
        performScale.BeginAnimation(ScaleTransform.ScaleYProperty, Track(1, 0.94));
    }

    /// <summary>The dance's wiggle: ±6° on every step, easing back each time.</summary>
    public void Wiggle(int steps, double stepDuration)
    {
        var total = steps * stepDuration;
        var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(total), FillBehavior = FillBehavior.Stop };
        for (var i = 0; i < steps; i++)
        {
            var start = i * stepDuration;
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(i % 2 == 0 ? 6 : -6, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(start))));
            a.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(start + stepDuration * 0.9)), new KeySpline(0, 0, 0.58, 1)));
        }
        a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(total))));
        rotate.BeginAnimation(RotateTransform.AngleProperty, a);
    }

    public void EndPerformance()
    {
        rotate.BeginAnimation(RotateTransform.AngleProperty, null);
        rotate.Angle = 0;
        performScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        performScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        performScale.ScaleX = performScale.ScaleY = 1;
    }

    static void Stop(Animatable target, DependencyProperty property, double value)
    {
        target.BeginAnimation(property, null);
        target.SetValue(property, value);
    }
}
