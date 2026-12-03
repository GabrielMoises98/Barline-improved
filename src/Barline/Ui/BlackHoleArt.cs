using System.Windows;
using System.Windows.Media;

namespace Barline.Ui;

/// <summary>
/// Draws a small black hole: a glowing accretion disk seen nearly edge-on, the thin
/// ring of light bent around the hole, and the hole itself.
/// </summary>
/// <remarks>
/// <para>
/// Everything is soft light, built from gradients rather than outlines. At taskbar size
/// a stroked ellipse reads as a hard orange hoop and a filled circle as a black blob;
/// light that fades at its edges reads as glow.
/// </para>
/// <para>
/// The disk is drawn behind the hole, and its near edge as a thin bright band across
/// the front. Between them, the light ring around the hole is the far side of the
/// disk bent up over the top and down under the bottom by gravity, which is what
/// makes the shape read as a black hole.
/// </para>
/// </remarks>
internal static class BlackHoleArt
{
    private static readonly Brush Disk = Frozen(new RadialGradientBrush
    {
        GradientStops =
        {
            new GradientStop(Color.FromArgb(0, 255, 200, 140), 0d),
            new GradientStop(Color.FromArgb(0, 255, 200, 140), 0.24d),
            new GradientStop(Color.FromArgb(255, 255, 246, 225), 0.34d),
            new GradientStop(Color.FromArgb(200, 255, 196, 120), 0.5d),
            new GradientStop(Color.FromArgb(90, 240, 130, 60), 0.72d),
            new GradientStop(Color.FromArgb(0, 200, 90, 40), 1d),
        },
    });

    /// <summary>
    /// The ring of bent light hugging the hole: bright just outside the edge, gone a
    /// little further out.
    /// </summary>
    private static readonly Brush Ring = Frozen(new RadialGradientBrush
    {
        GradientStops =
        {
            new GradientStop(Color.FromArgb(0, 255, 230, 190), 0d),
            new GradientStop(Color.FromArgb(0, 255, 230, 190), 0.5d),
            new GradientStop(Color.FromArgb(255, 255, 244, 220), 0.56d),
            new GradientStop(Color.FromArgb(150, 255, 200, 130), 0.64d),
            new GradientStop(Color.FromArgb(40, 255, 160, 90), 0.8d),
            new GradientStop(Color.FromArgb(0, 255, 140, 70), 1d),
        },
    });

    /// <summary>The hole: solid in the middle, softening at the rim instead of a hard edge.</summary>
    private static readonly Brush Shadow = Frozen(new RadialGradientBrush
    {
        GradientStops =
        {
            new GradientStop(Color.FromArgb(255, 0, 0, 0), 0d),
            new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.8d),
            new GradientStop(Color.FromArgb(0, 0, 0, 0), 1d),
        },
    });

    private static readonly Brush Haze = Frozen(new RadialGradientBrush(
        Color.FromArgb(55, 255, 170, 90),
        Color.FromArgb(0, 255, 140, 60)));

    /// <summary>
    /// The side of the disk turning toward you is brighter. Used as an opacity mask
    /// across the disk, brightest on the left.
    /// </summary>
    private static readonly Brush Beaming = Frozen(new LinearGradientBrush(
        Color.FromArgb(255, 0, 0, 0),
        Color.FromArgb(110, 0, 0, 0),
        0d));

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    /// <param name="dc">Where to draw.</param>
    /// <param name="center">The hole's center.</param>
    /// <param name="radius">The hole's radius, in logical pixels.</param>
    /// <param name="tilt">How far the disk is tilted, in degrees.</param>
    /// <param name="orbit">
    /// The disk's clock, in seconds of orbit. It runs faster while the music peaks, so
    /// everything circling the hole speeds up with it.
    /// </param>
    /// <param name="time">Plain time, in seconds, for the slow wobble.</param>
    /// <param name="peak">How hard the music under it is peaking, 0..1.</param>
    /// <param name="opacity">Overall opacity.</param>
    public static void Draw(
        DrawingContext dc, Point center, double radius, double tilt, double orbit, double time, double peak, double opacity)
    {
        double r = radius;

        // The disk precesses: it tilts slowly one way and back, and opens and closes a
        // little as it does, so it never sits still even in silence.
        double wobble = Math.Sin(time * 0.35d);
        double rx = r * 3.8d;
        double ry = r * (0.62d + (wobble * 0.12d) + (peak * 0.12d));
        tilt += wobble * 5d;

        dc.PushOpacity(Math.Clamp(opacity, 0d, 1d));
        dc.PushTransform(new RotateTransform(tilt, center.X, center.Y));

        // A faint warm haze, breathing slowly and swelling with the music.
        double breathe = 0.5d + (0.5d * Math.Sin(time * 0.9d));
        dc.PushOpacity(0.5d + (breathe * 0.15d) + (peak * 0.35d));
        dc.DrawEllipse(Haze, null, center, rx * 1.15d, r * 2.4d);
        dc.Pop();

        // The disk and everything in its far half, behind the hole.
        dc.PushOpacityMask(Beaming);
        dc.PushOpacity(0.85d + (peak * 0.15d));
        dc.DrawEllipse(Disk, null, center, rx, ry);
        dc.Pop();
        DrawStreaks(dc, center, rx, ry, orbit, peak, nearSide: false);
        DrawInfall(dc, center, r, rx, ry, orbit, peak);
        dc.Pop();

        // The light bent around the hole, shimmering, then the hole over it.
        double ringRadius = r * (1.9d + (peak * 0.15d) + (Math.Sin(time * 2.3d) * 0.04d));
        dc.PushOpacity(0.75d + (breathe * 0.1d) + (peak * 0.15d));
        dc.DrawEllipse(Ring, null, center, ringRadius, ringRadius);
        dc.Pop();
        dc.DrawEllipse(Shadow, null, center, r * 1.1d, r * 1.1d);

        // The near edge of the disk crossing in front, with its streaks.
        dc.PushOpacityMask(Beaming);
        dc.PushOpacity(0.9d + (peak * 0.1d));
        dc.DrawEllipse(Band, null, new Point(center.X, center.Y + (r * 0.08d)), r * 2.6d, r * (0.2d + (peak * 0.06d)));
        dc.Pop();
        DrawStreaks(dc, center, rx, ry, orbit, peak, nearSide: true);
        dc.Pop();

        dc.Pop();
        dc.Pop();
    }

    private static readonly Brush Band = Frozen(new RadialGradientBrush
    {
        GradientStops =
        {
            new GradientStop(Color.FromArgb(255, 255, 250, 235), 0d),
            new GradientStop(Color.FromArgb(230, 255, 215, 150), 0.45d),
            new GradientStop(Color.FromArgb(110, 250, 160, 80), 0.75d),
            new GradientStop(Color.FromArgb(0, 230, 120, 50), 1d),
        },
    });

    /// <summary>Where each streak orbits, as a share of the disk's size, and where it starts.</summary>
    private static readonly (double Distance, double Offset)[] Streaks =
    [
        (0.36d, 0.0d), (0.42d, 2.1d), (0.5d, 4.0d), (0.58d, 1.1d),
        (0.66d, 3.3d), (0.74d, 5.2d), (0.84d, 0.6d), (0.46d, 3.0d),
    ];

    /// <summary>
    /// Bright knots of gas orbiting in the disk, the inner ones fastest, as orbits are.
    /// Drawn in two passes: those on the far side go behind the hole, those on the near
    /// side cross in front of it.
    /// </summary>
    private static void DrawStreaks(DrawingContext dc, Point center, double rx, double ry, double orbit, double peak, bool nearSide)
    {
        foreach (var (distance, offset) in Streaks)
        {
            // Kepler: the period grows with distance to the power of one and a half.
            double speed = 0.9d / Math.Pow(distance / 0.36d, 1.5d);
            double a = (orbit * speed) + offset;
            double sin = Math.Sin(a);
            if ((sin >= 0d) != nearSide) continue;

            var at = new Point(center.X + (Math.Cos(a) * rx * distance), center.Y + (sin * ry * distance));

            // Seen edge-on, a knot moving across the face is long and thin; one coming
            // round the side is short and foreshortened.
            double stretch = Math.Abs(sin);
            double length = rx * (0.06d + (0.14d * stretch));
            double alpha = (0.7d + (0.3d * peak)) * (1.15d - distance) * 1.3d;

            dc.PushOpacity(Math.Clamp(alpha, 0d, 1d));
            dc.DrawEllipse(Knot, null, at, length, ry * 0.16d);
            dc.Pop();
        }
    }

    private const int InfallCount = 7;

    /// <summary>
    /// Specks of matter spiraling in from outside the disk, speeding up and dimming as
    /// they fall, and gone at the edge of the hole. Worked out from the clock alone, so
    /// nothing needs remembering between frames.
    /// </summary>
    private static void DrawInfall(DrawingContext dc, Point center, double r, double rx, double ry, double orbit, double peak)
    {
        const double fall = 3.2d;

        for (int k = 0; k < InfallCount; k++)
        {
            double clock = (orbit / fall) + (k / (double)InfallCount);
            double t = clock - Math.Floor(clock);
            int lap = (int)Math.Floor(clock);

            // Each lap starts from a different direction, so they do not retrace a path.
            double start = (k * 2.4d) + (lap * 1.7d);

            double reach = 1.25d - (1.1d * t * t);
            double a = start + (t * t * 9d);
            double distance = Math.Max(r * 0.9d, rx * reach * 0.5d);

            var at = new Point(center.X + (Math.Cos(a) * distance), center.Y + (Math.Sin(a) * distance * (ry / rx) * 1.4d));

            double alpha = Math.Sin(Math.PI * t) * (0.35d + (0.65d * peak));
            double size = 0.6d + ((1d - t) * 0.5d);

            dc.PushOpacity(Math.Clamp(alpha, 0d, 1d));
            dc.DrawEllipse(Speck, null, at, size * 1.6d, size);
            dc.Pop();
        }
    }

    private static readonly Brush Knot = Frozen(new RadialGradientBrush(
        Color.FromArgb(255, 255, 252, 240),
        Color.FromArgb(0, 255, 210, 140)));

    private static readonly Brush Speck = Frozen(new RadialGradientBrush(
        Color.FromArgb(255, 255, 240, 210),
        Color.FromArgb(0, 255, 180, 100)));
}
