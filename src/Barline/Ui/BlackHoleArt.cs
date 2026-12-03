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

    /// <summary>
    /// The side of the disk turning toward you is brighter. Used as an opacity mask
    /// across the disk, brightest on the left.
    /// </summary>
    private static readonly Brush Beaming = Frozen(new LinearGradientBrush(
        Color.FromArgb(255, 0, 0, 0),
        Color.FromArgb(110, 0, 0, 0),
        0d));

    /// <summary>The disk's colors, made from the cover's color.</summary>
    private sealed class Palette
    {
        public required Brush Disk { get; init; }
        public required Brush Ring { get; init; }
        public required Brush Haze { get; init; }
        public required Brush Band { get; init; }
        public required Brush Knot { get; init; }
        public required Brush Speck { get; init; }
    }

    /// <summary>The warm orange of a classic black hole, for when there is no cover color.</summary>
    private static readonly Color Warm = Color.FromRgb(255, 150, 70);

    private static Palette? _palette;
    private static Color _paletteFor;

    /// <summary>
    /// The palette for a color. The cover color slides from song to song, so it is
    /// rounded a little and the last palette kept, to avoid rebuilding every frame.
    /// </summary>
    private static Palette PaletteFor(Color tint)
    {
        var key = Color.FromRgb((byte)(tint.R & 0xF8), (byte)(tint.G & 0xF8), (byte)(tint.B & 0xF8));
        if (_palette is not null && key == _paletteFor) return _palette;

        _paletteFor = key;
        _palette = Build(Vivid(key));
        return _palette;
    }

    /// <summary>
    /// The color at full brightness, so a dark cover still gives a glowing disk. White,
    /// grey and nearly colorless covers fall back to the warm orange.
    /// </summary>
    private static Color Vivid(Color c)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        int min = Math.Min(c.R, Math.Min(c.G, c.B));
        if (max < 16 || (max - min) / (double)max < 0.15d) return Warm;

        double k = 255d / max;
        return Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));
    }

    private static Palette Build(Color v)
    {
        // From white-hot nearest the hole out to the color itself, then darker.
        Color hot = Lerp(v, Colors.White, 0.85d);
        Color light = Lerp(v, Colors.White, 0.5d);
        Color mid = Lerp(v, Colors.White, 0.25d);
        Color edge = Color.FromRgb((byte)(v.R * 0.8d), (byte)(v.G * 0.8d), (byte)(v.B * 0.8d));

        return new Palette
        {
            Disk = Radial(
                (A(0, hot), 0d), (A(0, hot), 0.24d), (A(255, hot), 0.34d),
                (A(200, mid), 0.5d), (A(90, v), 0.72d), (A(0, edge), 1d)),

            // The ring of bent light hugging the hole: bright just outside the edge,
            // gone a little further out.
            Ring = Radial(
                (A(0, light), 0d), (A(0, light), 0.5d), (A(255, hot), 0.56d),
                (A(150, mid), 0.64d), (A(40, v), 0.8d), (A(0, v), 1d)),

            Haze = Radial((A(55, mid), 0d), (A(0, v), 1d)),

            Band = Radial(
                (A(255, hot), 0d), (A(230, light), 0.45d), (A(110, v), 0.75d), (A(0, edge), 1d)),

            Knot = Radial((A(255, Lerp(v, Colors.White, 0.92d)), 0d), (A(0, light), 1d)),
            Speck = Radial((A(255, hot), 0d), (A(0, mid), 1d)),
        };
    }

    private static Color A(byte alpha, Color c) => Color.FromArgb(alpha, c.R, c.G, c.B);

    private static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + ((b.R - a.R) * t)),
        (byte)(a.G + ((b.G - a.G) * t)),
        (byte)(a.B + ((b.B - a.B) * t)));

    private static Brush Radial(params (Color Color, double Offset)[] stops)
    {
        var brush = new RadialGradientBrush();
        foreach (var (color, offset) in stops) brush.GradientStops.Add(new GradientStop(color, offset));
        return Frozen(brush);
    }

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
    /// <param name="tint">The cover's color, which the disk glows in. White gives the classic warm orange.</param>
    public static void Draw(
        DrawingContext dc, Point center, double radius, double tilt, double orbit, double time, double peak, double opacity, Color tint)
    {
        double r = radius;
        var p = PaletteFor(tint);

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
        dc.DrawEllipse(p.Haze, null, center, rx * 1.15d, r * 2.4d);
        dc.Pop();

        // The disk and everything in its far half, behind the hole.
        dc.PushOpacityMask(Beaming);
        dc.PushOpacity(0.85d + (peak * 0.15d));
        dc.DrawEllipse(p.Disk, null, center, rx, ry);
        dc.Pop();
        DrawStreaks(dc, p, center, rx, ry, orbit, peak, nearSide: false);
        DrawInfall(dc, p, center, r, rx, ry, orbit, peak);
        dc.Pop();

        // The light bent around the hole, shimmering, then the hole over it.
        double ringRadius = r * (1.9d + (peak * 0.15d) + (Math.Sin(time * 2.3d) * 0.04d));
        dc.PushOpacity(0.75d + (breathe * 0.1d) + (peak * 0.15d));
        dc.DrawEllipse(p.Ring, null, center, ringRadius, ringRadius);
        dc.Pop();
        dc.DrawEllipse(Shadow, null, center, r * 1.1d, r * 1.1d);

        // The near edge of the disk crossing in front, with its streaks.
        dc.PushOpacityMask(Beaming);
        dc.PushOpacity(0.9d + (peak * 0.1d));
        dc.DrawEllipse(p.Band, null, new Point(center.X, center.Y + (r * 0.08d)), r * 2.6d, r * (0.2d + (peak * 0.06d)));
        dc.Pop();
        DrawStreaks(dc, p, center, rx, ry, orbit, peak, nearSide: true);
        dc.Pop();

        dc.Pop();
        dc.Pop();
    }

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
    private static void DrawStreaks(DrawingContext dc, Palette p, Point center, double rx, double ry, double orbit, double peak, bool nearSide)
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
            dc.DrawEllipse(p.Knot, null, at, length, ry * 0.16d);
            dc.Pop();
        }
    }

    private const int InfallCount = 7;

    /// <summary>
    /// Specks of matter spiraling in from outside the disk, speeding up and dimming as
    /// they fall, and gone at the edge of the hole. Worked out from the clock alone, so
    /// nothing needs remembering between frames.
    /// </summary>
    private static void DrawInfall(DrawingContext dc, Palette p, Point center, double r, double rx, double ry, double orbit, double peak)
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
            dc.DrawEllipse(p.Speck, null, at, size * 1.6d, size);
            dc.Pop();
        }
    }

}
