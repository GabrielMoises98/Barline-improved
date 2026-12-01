using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Barline.Ui;

/// <summary>
/// Line-change animations shared by the widget and the panel. Each works on two
/// overlaid layers: the incoming line, and a frozen copy of the outgoing one.
/// </summary>
internal static class LyricTransitions
{
    /// <summary>How blurred a line is at the far end of a slide.</summary>
    private const double SlideBlur = 6d;

    /// <summary>
    /// The new line rises into place from below while coming into focus; the old one
    /// drifts up and out of focus as it fades. Both at once, over the whole duration.
    /// </summary>
    /// <param name="distance">How far the lines travel, in logical pixels.</param>
    public static void Slide(UIElement incoming, UIElement outgoing, double distance, TimeSpan duration)
    {
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        var easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };

        double outgoingFrom = outgoing.Opacity;

        // Incoming: up from below, into focus, fading in.
        Animate(incoming, from: distance, to: 0d, blurFrom: SlideBlur, blurTo: 0d,
            opacityFrom: 0d, opacityTo: 1d, duration, easeOut);

        // Outgoing: up and away, out of focus, fading out — at the same pace, so the
        // two read as one motion.
        Animate(outgoing, from: 0d, to: -distance * 0.8d, blurFrom: 0d, blurTo: SlideBlur,
            opacityFrom: outgoingFrom, opacityTo: 0d, duration, easeIn);
    }

    /// <summary>Puts a layer back to rest: in place, sharp, at the given opacity.</summary>
    public static void Reset(UIElement element, double opacity)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = opacity;

        if (element.RenderTransform is TranslateTransform translate)
        {
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            translate.Y = 0d;
        }

        element.Effect = null;
    }

    private static void Animate(
        UIElement element,
        double from,
        double to,
        double blurFrom,
        double blurTo,
        double opacityFrom,
        double opacityTo,
        TimeSpan duration,
        IEasingFunction ease)
    {
        if (element.RenderTransform is not TranslateTransform translate)
        {
            translate = new TranslateTransform();
            element.RenderTransform = translate;
        }

        var blur = new BlurEffect { Radius = blurFrom, KernelType = KernelType.Gaussian };
        element.Effect = blur;

        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(from, to, duration) { EasingFunction = ease });

        var radius = new DoubleAnimation(blurFrom, blurTo, duration) { EasingFunction = ease };

        // A blur left at radius 0 still renders through the effect pipeline, which
        // softens text slightly. Take it off once the line has landed in focus.
        if (blurTo == 0d)
        {
            radius.Completed += (_, _) =>
            {
                if (ReferenceEquals(element.Effect, blur)) element.Effect = null;
            };
        }

        blur.BeginAnimation(BlurEffect.RadiusProperty, radius);

        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(opacityFrom, opacityTo, duration) { EasingFunction = ease });
    }
}
