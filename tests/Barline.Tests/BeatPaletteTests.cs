using System.Windows.Media;
using Barline.Ui;
using Xunit;

namespace Barline.Tests;

/// <summary>
/// The beat effect's colors: with a cover, the cover's own color, kept close and only
/// lifted enough to glow; without one, or for a colorless one, the color wheel.
/// </summary>
public class BeatPaletteTests
{
    private const double Frame = 1d / 60d;

    /// <summary>Runs the palette for a few seconds on one cover, long enough to settle on it.</summary>
    private static BeatPalette SettledOn(Color? cover, double seconds = 5d)
    {
        var palette = new BeatPalette();
        for (double t = 0d; t < seconds; t += Frame) palette.Update(cover, Frame, 0.5d);
        return palette;
    }

    private static (double Hue, double Saturation, double Lightness) Body(BeatPalette palette) =>
        ColorMath.ToHsl(palette.ColorFor(palette.Hue, BeatPalette.BaseLightness));

    private static double Distance(double a, double b) => Math.Abs(((((b - a) % 360d) + 540d) % 360d) - 180d);

    [Fact]
    public void A_muted_cover_stays_muted()
    {
        var palette = SettledOn(ColorMath.FromHsl(30d, 0.3d, 0.55d));
        var (hue, saturation, lightness) = Body(palette);

        Assert.True(palette.Tinted);
        Assert.InRange(saturation, 0.27d, 0.33d);
        Assert.InRange(lightness, 0.52d, 0.58d);
        Assert.InRange(Distance(hue, 30d), 0d, 4d);
    }

    [Fact]
    public void A_dark_cover_is_lifted_only_enough_to_glow()
    {
        var (hue, saturation, lightness) = Body(SettledOn(ColorMath.FromHsl(220d, 0.6d, 0.2d)));

        Assert.InRange(lightness, BeatPalette.GlowFloor - 0.03d, BeatPalette.GlowFloor + 0.03d);
        Assert.InRange(saturation, 0.56d, 0.64d);
        Assert.InRange(Distance(hue, 220d), 0d, 4d);
    }

    [Fact]
    public void A_light_cover_keeps_its_lightness()
    {
        var (_, saturation, lightness) = Body(SettledOn(ColorMath.FromHsl(100d, 0.5d, 0.75d)));

        Assert.InRange(lightness, 0.72d, 0.78d);
        Assert.InRange(saturation, 0.45d, 0.55d);
    }

    [Fact]
    public void A_hot_core_is_a_lighter_version_of_the_cover_not_a_neon_one()
    {
        var palette = SettledOn(ColorMath.FromHsl(30d, 0.3d, 0.55d));

        var body = ColorMath.ToHsl(palette.ColorFor(palette.Hue, BeatPalette.BaseLightness));
        var core = ColorMath.ToHsl(palette.ColorFor(palette.Hue, 0.85d));

        Assert.True(core.Lightness > body.Lightness + 0.2d);
        Assert.InRange(core.Saturation, 0.25d, 0.35d);
    }

    [Fact]
    public void Every_hue_stays_within_a_few_degrees_of_the_cover_even_on_the_hardest_kicks()
    {
        const double cover = 300d;
        var palette = SettledOn(ColorMath.FromHsl(cover, 0.7d, 0.5d));
        var hues = new List<double>();

        for (int frame = 0; frame < 600; frame++)
        {
            palette.Update(ColorMath.FromHsl(cover, 0.7d, 0.5d), Frame, 1d);

            // Every frame a kick, the hardest ones included, and streaks and sparks at the
            // very ends of their spread.
            double kick = palette.OnKick(frame % 2 == 0 ? 1d : 0.5d);
            hues.Add(kick);
            hues.Add(kick + palette.Spread(22d));
            hues.Add(kick - palette.Spread(22d));
            hues.Add(palette.StreakHue(-1d));
            hues.Add(palette.StreakHue(1d));
            hues.Add(palette.Hue + palette.Spread(20d));
        }

        Assert.All(hues, h => Assert.InRange(Distance(h, cover), 0d, 8d));
    }

    [Fact]
    public void A_muted_cover_under_the_old_cutoff_is_still_followed()
    {
        // 12% saturation: counted as colorless before, and a clear, if quiet, color.
        var palette = SettledOn(ColorMath.FromHsl(20d, 0.12d, 0.5d));

        Assert.True(palette.Tinted);
        Assert.InRange(Distance(Body(palette).Hue, 20d), 0d, 4d);
    }

    [Theory]
    [InlineData(128, 128, 128)]
    [InlineData(250, 248, 246)]
    [InlineData(20, 18, 22)]
    public void A_nearly_colorless_cover_falls_back_to_the_wheel(byte r, byte g, byte b)
    {
        var palette = SettledOn(Color.FromRgb(r, g, b));

        Assert.False(palette.Tinted);
        Assert.InRange(Body(palette).Saturation, 0.9d, 1d);
    }

    [Fact]
    public void Without_a_cover_the_colors_wheel_round()
    {
        var palette = SettledOn(null, seconds: 1d);
        double before = palette.Hue;

        for (int frame = 0; frame < 60; frame++) palette.Update(null, Frame, 0.5d);

        Assert.False(palette.Tinted);
        Assert.InRange(Distance(before, palette.Hue), 15d, 60d);
        Assert.InRange(Body(palette).Saturation, 0.9d, 1d);
    }
}
