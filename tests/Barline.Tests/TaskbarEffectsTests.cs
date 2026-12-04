using Barline.Audio;
using Xunit;

namespace Barline.Tests;

public sealed class TempoMeterTests
{
    /// <summary>
    /// Sixty frames a second of bass loudness: a floor with some noise, and kicks that
    /// jump up and decay. Some kicks come out weak, as a busy mix muffles them.
    /// </summary>
    private static TempoMeter Play(double bpm, double seconds, double weakShare = 0d, bool kicks = true, int seed = 1)
    {
        var random = new Random(seed);
        var meter = new TempoMeter();
        double beat = 60d / bpm, nextKick = 0d, level = -20d, previous = -20d;

        for (double t = 0d; t < seconds; t += 1d / 60d)
        {
            if (kicks && t >= nextKick)
            {
                nextKick += beat;
                level = random.NextDouble() < weakShare ? -14d : -3d;
            }

            level += (-20d - level) * (1d - Math.Exp(-(1d / 60d) / 0.08d));
            double heard = level + (random.NextDouble() * 1.5d);
            meter.Update(Math.Max(0d, heard - previous), 1d / 60d);
            previous = heard;
        }

        return meter;
    }

    [Theory]
    [InlineData(150d)]
    [InlineData(175d)]
    [InlineData(200d)]
    [InlineData(128d)]
    [InlineData(90d)]
    public void Finds_the_tempo_of_steady_kicks(double bpm)
    {
        var meter = Play(bpm, 8d);

        Assert.InRange(meter.Bpm, bpm * 0.96d, bpm * 1.04d);
        Assert.True(meter.Periodicity > 0.5d, $"periodicity {meter.Periodicity:0.00}");
    }

    [Fact]
    public void Muffled_kicks_do_not_move_the_tempo()
    {
        var meter = Play(175d, 8d, weakShare: 0.4d);

        Assert.InRange(meter.Bpm, 168d, 182d);
        Assert.True(meter.Periodicity > 0.4d, $"periodicity {meter.Periodicity:0.00}");
    }

    [Fact]
    public void Noise_has_no_rhythm()
    {
        var meter = Play(150d, 8d, kicks: false);

        Assert.True(meter.Periodicity < 0.25d, $"periodicity {meter.Periodicity:0.00}");
    }

    [Fact]
    public void Too_little_music_says_nothing()
    {
        var meter = Play(150d, 1.5d);

        Assert.Equal(0d, meter.Bpm);
    }

    [Theory]
    [InlineData(200d, 0.8d, 0.7d, 3d, true)]    // uptempo
    [InlineData(150d, 0.55d, 0.4d, 2d, true)]   // hardstyle, kicks barely caught one by one
    [InlineData(75d, 0.4d, 0.5d, 8d, true)]     // dubstep: half-time kick, busy hits
    [InlineData(90d, 0.85d, 0.7d, 3d, false)]   // hip hop
    [InlineData(120d, 0.7d, 0.5d, 3d, false)]   // pop
    [InlineData(170d, 0.08d, 0.4d, 2d, false)]  // fast, but only noise-level pulse
    [InlineData(0d, 0d, 0d, 1d, false)]         // no rhythm
    public void Heaviness_follows_fast_or_dense_hits(double bpm, double periodicity, double punch, double onsets, bool heavy)
    {
        double h = TempoMeter.Heaviness(bpm, periodicity, punch, onsets);

        Assert.Equal(heavy, h >= 0.5d);
    }

    [Fact]
    public void Onset_rate_counts_the_last_four_seconds()
    {
        var rate = new OnsetRate();
        for (int i = 0; i < 300; i++) rate.Update(i % 10 == 0 ? 1 : 0, 1d / 30d);

        Assert.InRange(rate.PerSecond, 2.5d, 3.5d);
    }
}
