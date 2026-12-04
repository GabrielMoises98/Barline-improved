using System.Windows.Media;

namespace Barline.Ui;

/// <summary>
/// The colors the beat effect draws in. Given the album art's color it uses that color
/// itself, the way the night sky does: its saturation kept, its lightness lifted only as
/// far as it needs to glow, and its hue moved by a few degrees at most. A colorless
/// cover, given as a gray, is drawn in white or silver by its own lightness, the way the
/// night sky's stars go white. Only when not given a color at all does it wheel through vivid hues.
/// </summary>
/// <remarks>
/// Everything drawn asks for a color by hue and by a lightness that says what it is: the
/// body of a thing is drawn at <see cref="BaseLightness"/>, its hot core lighter, a soft
/// glow a little darker. On the wheel that lightness is used as it is; following a cover,
/// it moves the cover's own lightness by the same amount, so a hot core of a muted cover
/// is a lighter muted color rather than a neon one.
/// </remarks>
internal sealed class BeatPalette
{
    /// <summary>
    /// A cover color whose strongest channel is within this much of its weakest, 0..1,
    /// counts as colorless: grays, near-whites and near-blacks, drawn in white or silver.
    /// </summary>
    public const double ColorlessChroma = 0.06d;

    /// <summary>The least lightness a cover's color is drawn at, so a dark cover still glows.</summary>
    public const double GlowFloor = 0.5d;

    /// <summary>
    /// The lightness a black cover is drawn at: silver. Lighter colorless covers are
    /// drawn lighter in step, up to white for a white one.
    /// </summary>
    public const double Silver = 0.65d;

    /// <summary>The lightness the body of a thing is drawn at; see the remarks.</summary>
    public const double BaseLightness = 0.6d;

    /// <summary>
    /// Following a cover, every spread of hue is cut to this fraction of what it is on the
    /// wheel, so nothing strays more than a few degrees from the cover's color.
    /// </summary>
    private const double TintedSpread = 0.1d;

    private const double WheelSaturation = 0.95d;

    /// <summary>How quickly the colors move to a new cover, in seconds.</summary>
    private const double Settle = 0.6d;

    private double _hue = 200d, _saturation = WheelSaturation, _lightness = BaseLightness, _time;
    private int _accent;

    /// <summary>True while the colors follow a cover, colorless ones included, rather than the wheel.</summary>
    public bool Tinted { get; private set; }

    /// <summary>The hue everything is built around right now, in degrees.</summary>
    public double Hue => _hue;

    /// <summary>
    /// Moves the colors on by <paramref name="dt"/> seconds: toward the cover's color when
    /// there is a cover, round the wheel when there is none (null), quicker while the
    /// music is loud.
    /// </summary>
    public void Update(Color? cover, double dt, double energy)
    {
        _time += dt;
        double ease = 1d - Math.Exp(-dt / Settle);

        Tinted = cover is not null;

        if (cover is { } c && Chroma(c) < ColorlessChroma)
        {
            // Colorless: white or silver, lighter for a lighter cover. The hue is left
            // where it is, since without saturation it shows nowhere.
            var (_, _, lightness) = ColorMath.ToHsl(c);
            _saturation += (0d - _saturation) * ease;
            _lightness += ((Silver + ((1d - Silver) * lightness)) - _lightness) * ease;
        }
        else if (cover is { } colored)
        {
            var (hue, saturation, lightness) = ColorMath.ToHsl(colored);

            // The cover's own hue, swaying a few degrees either side of it.
            double target = hue + Spread(Math.Sin(_time * 0.35d) * 18d);
            _hue = Wrap(_hue + (Turn(_hue, target) * ease));
            _saturation += (saturation - _saturation) * ease;
            _lightness += (Math.Max(lightness, GlowFloor) - _lightness) * ease;
        }
        else
        {
            _hue = Wrap(_hue + (dt * (10d + (40d * energy))));
            _saturation += (WheelSaturation - _saturation) * ease;
            _lightness += (BaseLightness - _lightness) * ease;
        }
    }

    /// <summary>
    /// The hue for what a kick sets off. On the wheel every kick jumps the colors on;
    /// following a cover the kicks step a few degrees either side of its hue in turn.
    /// </summary>
    public double OnKick(double strength)
    {
        if (!Tinted)
        {
            _hue = Wrap(_hue + 30d + (50d * strength));
            return _hue;
        }

        _accent = (_accent + 1) % 3;
        return Wrap(_hue + Spread(_accent switch { 1 => 28d, 2 => -28d, _ => 0d }));
    }

    /// <summary>
    /// The hue for a streak, from <paramref name="jitter"/> between -1 and 1: near the
    /// cover's hue when following one, across the wheel from the current hue when not.
    /// </summary>
    public double StreakHue(double jitter) =>
        Tinted ? Wrap(_hue + Spread(35d * jitter)) : Wrap(_hue + 150d + (30d * jitter));

    /// <summary>A spread of hue as far as it goes: whole on the wheel, a few degrees following a cover.</summary>
    public double Spread(double degrees) => Tinted ? degrees * TintedSpread : degrees;

    /// <summary>
    /// The color to draw something in, at a hue and at a lightness that says what it is
    /// (see the remarks). Rounded a little, so the brushes built from it can be cached.
    /// </summary>
    public Color ColorFor(double hue, double lightness)
    {
        // The wheel turns all the time, so its hues come in coarse steps; a cover's stay put.
        double h = Tinted ? Math.Round(hue) : Math.Round(hue / 10d) * 10d;
        double s = Math.Round(_saturation * 50d) / 50d;
        double l = Math.Round(Math.Clamp(_lightness + (lightness - BaseLightness), 0d, 0.95d) * 50d) / 50d;

        return ColorMath.FromHsl(h, s, l);
    }

    /// <summary>How far a color's strongest channel is from its weakest, 0..1.</summary>
    public static double Chroma(Color color) =>
        (Math.Max(color.R, Math.Max(color.G, color.B)) - Math.Min(color.R, Math.Min(color.G, color.B))) / 255d;

    private static double Wrap(double hue) => ((hue % 360d) + 360d) % 360d;

    /// <summary>The shorter way round the color wheel from one hue to another, in degrees.</summary>
    private static double Turn(double from, double to) => ((((to - from) % 360d) + 540d) % 360d) - 180d;
}
