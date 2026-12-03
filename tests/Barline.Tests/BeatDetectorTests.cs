using Barline.Audio;
using Xunit;

namespace Barline.Tests;

/// <summary>
/// The beat detector that drives the beat effect on the taskbar, fed synthetic bass
/// levels at 60 frames a second the way the effect feeds it.
/// </summary>
public class BeatDetectorTests
{
    private const double Frame = 1d / 60d;

    /// <summary>
    /// A bass level with a kick every <paramref name="period"/> seconds: a quick rise
    /// from <paramref name="floor"/> to <paramref name="floor"/> + <paramref name="height"/>
    /// over four frames, the way the 85ms transform window smears it, then a decay back.
    /// </summary>
    private static Func<double, double> Kicks(double period, double floor, double height, double noise = 0d, int seed = 1)
    {
        var random = new Random(seed);

        return t =>
        {
            double since = t % period;
            double rise = 4d * Frame;
            double shape = since < rise
                ? since / rise
                : Math.Exp(-(since - rise) / 0.12d);

            return floor + (height * shape) + ((random.NextDouble() - 0.5d) * 2d * noise);
        };
    }

    /// <summary>Runs the detector over a signal and returns the times it heard a beat.</summary>
    private static List<double> BeatTimes(BeatDetector detector, Func<double, double> signal, double seconds)
    {
        var beats = new List<double>();

        for (int i = 0; i * Frame < seconds; i++)
        {
            double t = i * Frame;
            detector.Update(signal(t), Frame);
            if (detector.Beat) beats.Add(t);
        }

        return beats;
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(0.4d)]
    [InlineData(1d)]
    public void A_steady_level_never_beats(double level)
    {
        var beats = BeatTimes(new BeatDetector { Sensitivity = 1d }, _ => level, 10d);

        Assert.Empty(beats);
    }

    [Fact]
    public void Each_kick_at_120_bpm_is_heard_exactly_once()
    {
        var detector = new BeatDetector();

        var beats = BeatTimes(detector, Kicks(period: 0.5d, floor: 0.5d, height: 0.45d, noise: 0.02d), 8d);

        // After the first second, so the averages have settled: kicks at 1.0, 1.5 … 7.5.
        var settled = beats.Where(t => t >= 1d - Frame).ToList();
        Assert.Equal(14, settled.Count);

        // And each one close to its kick, not a frame of the decay after it.
        Assert.All(settled, t => Assert.InRange(t % 0.5d, 0d, 6d * Frame));
    }

    [Fact]
    public void A_small_wobble_is_not_a_beat_at_the_default_sensitivity()
    {
        var random = new Random(7);

        var beats = BeatTimes(new BeatDetector(), _ => 0.6d + ((random.NextDouble() - 0.5d) * 0.06d), 10d);

        Assert.DoesNotContain(beats, t => t >= 1d);
    }

    [Fact]
    public void Higher_sensitivity_hears_softer_hits()
    {
        var soft = Kicks(period: 0.5d, floor: 0.6d, height: 0.14d, noise: 0.01d);

        int dull = BeatTimes(new BeatDetector { Sensitivity = 0d }, soft, 8d).Count(t => t >= 1d);
        int keen = BeatTimes(new BeatDetector { Sensitivity = 1d }, soft, 8d).Count(t => t >= 1d);

        Assert.True(keen > dull, $"keen {keen} should hear more than dull {dull}");
        Assert.InRange(keen, 12, 14);
    }

    [Fact]
    public void Beats_never_come_closer_than_the_minimum_interval()
    {
        var detector = new BeatDetector { Sensitivity = 1d, MinInterval = 0.25d };

        // Hits every 0.1s, far faster than the detector is allowed to fire.
        var beats = BeatTimes(detector, Kicks(period: 0.1d, floor: 0.3d, height: 0.6d), 6d);

        Assert.NotEmpty(beats);
        for (int i = 1; i < beats.Count; i++)
            Assert.True(beats[i] - beats[i - 1] >= 0.25d - 1e-9, $"beats {beats[i - 1]:F3} and {beats[i]:F3} are too close");
    }

    [Fact]
    public void The_pulse_jumps_on_a_beat_and_falls_away()
    {
        var detector = new BeatDetector();
        var signal = Kicks(period: 2d, floor: 0.4d, height: 0.5d);

        // Settle on the floor first, then let one kick through.
        for (double t = 0d; t < 1.5d; t += Frame) detector.Update(0.4d, Frame);

        double t0 = 0d;
        while (!detector.Beat && t0 < 0.5d)
        {
            detector.Update(signal(t0), Frame);
            t0 += Frame;
        }

        Assert.True(detector.Beat);
        Assert.InRange(detector.Strength, 0.3d, 1d);
        Assert.Equal(detector.Strength, detector.Pulse, 6);

        for (int i = 0; i < 30; i++) detector.Update(0.4d, Frame);

        Assert.True(detector.Pulse < 0.2d, $"pulse {detector.Pulse:F3} should have fallen away after half a second");
    }

    [Fact]
    public void Reset_forgets_the_music_so_far()
    {
        var detector = new BeatDetector();
        BeatTimes(detector, Kicks(period: 0.5d, floor: 0.5d, height: 0.45d), 3d);

        detector.Reset();

        Assert.Equal(0d, detector.Energy);
        Assert.Equal(0d, detector.Pulse);
        Assert.False(detector.Beat);
    }
}
