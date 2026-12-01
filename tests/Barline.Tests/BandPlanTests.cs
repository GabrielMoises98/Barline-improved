using Barline.Audio;
using Barline.Settings;
using Xunit;

namespace Barline.Tests;

/// <summary>
/// The band plan and level math behind the visualizer, adapted from FluentFlyout:
/// log-spaced bands from 40Hz to 8kHz, the loudest bin per band, a linear boost
/// toward the top, and one -50dB..0dB window.
/// </summary>
public class BandPlanTests
{
    public static TheoryData<int> SupportedCounts
    {
        get
        {
            var data = new TheoryData<int>();
            for (int count = WidgetSettings.MinBarCount; count <= WidgetSettings.MaxBarCount; count++)
                data.Add(count);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(SupportedCounts))]
    public void The_bands_tile_the_covered_span_without_gaps(int count)
    {
        var plan = SpectrumProcessor.BuildPlan(count);

        Assert.Equal(count, plan.Length);
        Assert.Equal(SpectrumProcessor.LowestHz, plan[0].LowHz, precision: 6);
        Assert.Equal(SpectrumProcessor.HighestHz, plan[^1].HighHz, precision: 6);

        for (int b = 1; b < plan.Length; b++)
            Assert.Equal(plan[b - 1].HighHz, plan[b].LowHz, precision: 6);
    }

    [Theory]
    [MemberData(nameof(SupportedCounts))]
    public void Higher_bands_get_more_boost(int count)
    {
        var plan = SpectrumProcessor.BuildPlan(count);

        Assert.Equal(1d, plan[0].Boost, precision: 10);

        for (int b = 1; b < plan.Length; b++)
            Assert.True(plan[b].Boost > plan[b - 1].Boost, $"band {b} is not boosted more than band {b - 1}");
    }

    /// <summary>Counts at which every band is at least a bin wide.</summary>
    public static TheoryData<int> ResolvedCounts
    {
        get
        {
            var data = new TheoryData<int>();
            for (int count = WidgetSettings.MinBarCount; count <= 24; count++)
                data.Add(count);
            return data;
        }
    }

    /// <summary>
    /// Past 24 the lowest bands are narrower than a bin. They read the amplitude at
    /// their own center rather than all reading the same bin, so they still differ.
    /// </summary>
    [Fact]
    public void Bands_narrower_than_a_bin_still_read_different_levels()
    {
        int count = WidgetSettings.MaxBarCount;
        const int sampleRate = 48000;
        var processor = new SpectrumProcessor(count);

        var samples = new float[SpectrumProcessor.FftSize];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = 0.2f * MathF.Sin(2f * MathF.PI * 55f * i / sampleRate);

        processor.Process(samples, sampleRate);
        var decibels = processor.Decibels();

        Assert.NotEqual(decibels[0], decibels[1], precision: 3);
        Assert.NotEqual(decibels[1], decibels[2], precision: 3);
    }

    /// <summary>
    /// What the 4096-point transform buys: up to 24 bands, each starts on a bin of its
    /// own, so no two bars are fed the same data.
    /// </summary>
    [Theory]
    [MemberData(nameof(ResolvedCounts))]
    public void Every_band_starts_on_its_own_bin(int count)
    {
        foreach (int sampleRate in new[] { 44100, 48000 })
        {
            var plan = SpectrumProcessor.BuildPlan(count);

            for (int b = 1; b < plan.Length; b++)
            {
                var previous = SpectrumProcessor.BinsFor(plan[b - 1], sampleRate);
                var current = SpectrumProcessor.BinsFor(plan[b], sampleRate);

                Assert.True(current.Start > previous.Start,
                    $"at {count} bands and {sampleRate}Hz, bands {b - 1} and {b} start on the same bin");
            }
        }
    }

    [Fact]
    public void A_tone_lights_its_own_band_and_not_the_others()
    {
        const int count = 12;
        const int sampleRate = 48000;
        var processor = new SpectrumProcessor(count);

        // 1kHz, comfortably inside one band.
        var samples = new float[SpectrumProcessor.FftSize];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = 0.5f * MathF.Sin(2f * MathF.PI * 1000f * i / sampleRate);

        processor.Process(samples, sampleRate);

        var levels = new double[count];
        processor.CopyTo(levels);

        var plan = SpectrumProcessor.BuildPlan(count);
        int toneBand = Array.FindIndex(plan, b => b.LowHz <= 1000d && 1000d < b.HighHz);

        Assert.True(levels[toneBand] > 0.8d, $"the tone's band only reached {levels[toneBand]:F2}");
        Assert.True(levels[0] < levels[toneBand], "the lowest band moved as much as the tone's");
    }

    /// <summary>
    /// The point of measuring against the loudest band: a quieter sound elsewhere shows
    /// as a clearly shorter bar, rather than every band landing near the same height.
    /// </summary>
    [Fact]
    public void A_much_quieter_tone_shows_a_clearly_shorter_bar()
    {
        const int count = 32;
        const int sampleRate = 48000;
        var processor = new SpectrumProcessor(count);

        var samples = new float[SpectrumProcessor.FftSize];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] =
                (0.5f * MathF.Sin(2f * MathF.PI * 1000f * i / sampleRate)) +
                (0.02f * MathF.Sin(2f * MathF.PI * 200f * i / sampleRate));
        }

        processor.Process(samples, sampleRate);

        var levels = new double[count];
        processor.CopyTo(levels);

        var plan = SpectrumProcessor.BuildPlan(count);
        int loud = Array.FindIndex(plan, b => b.LowHz <= 1000d && 1000d < b.HighHz);
        int quiet = Array.FindIndex(plan, b => b.LowHz <= 200d && 200d < b.HighHz);

        Assert.True(levels[loud] > 0.9d, $"the loud tone only reached {levels[loud]:F2}");
        Assert.True(levels[quiet] < levels[loud] * 0.5d,
            $"the quiet tone reached {levels[quiet]:F2} against {levels[loud]:F2}");
    }

    [Fact]
    public void Silence_leaves_every_bar_at_rest()
    {
        var processor = new SpectrumProcessor(8);
        processor.Process(new float[SpectrumProcessor.FftSize], 48000);

        var levels = new double[8];
        processor.CopyTo(levels);

        Assert.All(levels, level => Assert.Equal(0d, level));
    }
}
