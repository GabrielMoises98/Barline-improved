using System.Text.Json;
using Barline.Settings;
using Xunit;

namespace Barline.Tests;

/// <summary>The choice between the night sky and the beat effect, and the beat effect's own settings.</summary>
public class TaskbarEffectSettingsTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new TolerantEnumConverterFactory() },
    };

    [Fact]
    public void A_fresh_install_keeps_the_night_sky()
    {
        var settings = new WidgetSettings();

        Assert.Equal(SkyStyle.Stars, settings.SkyStyle);
        Assert.Equal(50, settings.BeatFlash);
        Assert.Equal(50, settings.BeatSensitivity);
        Assert.Equal(60, settings.BeatSparks);
        Assert.True(settings.BeatShockwaves);
        Assert.True(settings.BeatStreaks);
        Assert.True(settings.BeatSpectrum);
    }

    [Fact]
    public void The_beat_style_survives_a_round_trip_through_the_file()
    {
        var settings = new WidgetSettings { SkyStyle = SkyStyle.Beat, BeatFlash = 0, BeatSparks = 100 };

        string json = JsonSerializer.Serialize(settings, Options);
        var read = JsonSerializer.Deserialize<WidgetSettings>(json, Options)!;
        read.Normalize();

        Assert.Contains("\"SkyStyle\":\"Beat\"", json);
        Assert.Equal(SkyStyle.Beat, read.SkyStyle);
        Assert.Equal(0, read.BeatFlash);
        Assert.Equal(100, read.BeatSparks);
    }

    [Fact]
    public void An_unknown_style_falls_back_to_the_night_sky()
    {
        var fromFile = JsonSerializer.Deserialize<WidgetSettings>("{\"SkyStyle\":\"Lasers\"}", Options)!;
        fromFile.Normalize();

        var outOfRange = new WidgetSettings { SkyStyle = (SkyStyle)42 };
        outOfRange.Normalize();

        Assert.Equal(SkyStyle.Stars, fromFile.SkyStyle);
        Assert.Equal(SkyStyle.Stars, outOfRange.SkyStyle);
    }

    [Fact]
    public void Blend_keeps_the_night_sky_behind_it_until_told_otherwise()
    {
        Assert.Equal(BlendBackdrop.Space, new WidgetSettings().BlendBackdrop);
    }

    [Fact]
    public void The_ocean_backdrop_survives_a_round_trip_through_the_file()
    {
        var settings = new WidgetSettings { SkyStyle = SkyStyle.Blend, BlendBackdrop = BlendBackdrop.Ocean };

        string json = JsonSerializer.Serialize(settings, Options);
        var read = JsonSerializer.Deserialize<WidgetSettings>(json, Options)!;
        read.Normalize();

        Assert.Contains("\"BlendBackdrop\":\"Ocean\"", json);
        Assert.Equal(SkyStyle.Blend, read.SkyStyle);
        Assert.Equal(BlendBackdrop.Ocean, read.BlendBackdrop);
    }

    [Fact]
    public void An_unknown_backdrop_falls_back_to_the_night_sky()
    {
        var fromFile = JsonSerializer.Deserialize<WidgetSettings>("{\"BlendBackdrop\":\"Lava\"}", Options)!;
        fromFile.Normalize();

        var outOfRange = new WidgetSettings { BlendBackdrop = (BlendBackdrop)42 };
        outOfRange.Normalize();

        Assert.Equal(BlendBackdrop.Space, fromFile.BlendBackdrop);
        Assert.Equal(BlendBackdrop.Space, outOfRange.BlendBackdrop);
    }

    [Fact]
    public void Ocean_is_a_new_style_and_leaves_the_others_where_they_were()
    {
        // The file stores names, but the numbers still decide what Normalize() keeps.
        Assert.Equal(0, (int)SkyStyle.Stars);
        Assert.Equal(1, (int)SkyStyle.Beat);
        Assert.Equal(4, (int)SkyStyle.Blend);
        Assert.Equal(5, (int)SkyStyle.Ocean);

        var settings = new WidgetSettings { SkyStyle = SkyStyle.Ocean };
        string json = JsonSerializer.Serialize(settings, Options);
        var read = JsonSerializer.Deserialize<WidgetSettings>(json, Options)!;
        read.Normalize();

        Assert.Contains("\"SkyStyle\":\"Ocean\"", json);
        Assert.Equal(SkyStyle.Ocean, read.SkyStyle);
    }

    [Fact]
    public void A_fresh_install_draws_the_sea_as_it_was_first_drawn()
    {
        var settings = new WidgetSettings();

        Assert.Equal(6, settings.OceanPlankton);
        Assert.Equal(3, settings.OceanJellyfish);
        Assert.Equal(3, settings.OceanKelp);
        Assert.Equal(50, settings.OceanBubbles);
        Assert.Equal(4, settings.OceanLightShafts);
        Assert.Equal(14, settings.OceanShoalRate);
        Assert.Equal(3, settings.OceanMantaRate);
    }

    [Fact]
    public void Ocean_amounts_survive_a_round_trip_through_the_file()
    {
        var settings = new WidgetSettings
        {
            OceanPlankton = 0,
            OceanJellyfish = 5,
            OceanKelp = 1,
            OceanBubbles = 85,
            OceanLightShafts = 0,
            OceanShoalRate = 30,
            OceanMantaRate = 0,
        };

        string json = JsonSerializer.Serialize(settings, Options);
        var read = JsonSerializer.Deserialize<WidgetSettings>(json, Options)!;
        read.Normalize();

        Assert.Equal(0, read.OceanPlankton);
        Assert.Equal(5, read.OceanJellyfish);
        Assert.Equal(1, read.OceanKelp);
        Assert.Equal(85, read.OceanBubbles);
        Assert.Equal(0, read.OceanLightShafts);
        Assert.Equal(30, read.OceanShoalRate);
        Assert.Equal(0, read.OceanMantaRate);
    }

    [Fact]
    public void Ocean_amounts_are_clamped()
    {
        var high = new WidgetSettings
        {
            OceanPlankton = 99,
            OceanJellyfish = 99,
            OceanKelp = 99,
            OceanBubbles = 999,
            OceanLightShafts = 99,
            OceanShoalRate = 999,
            OceanMantaRate = 999,
        };
        high.Normalize();

        Assert.Equal(WidgetSettings.MaxOceanPlankton, high.OceanPlankton);
        Assert.Equal(WidgetSettings.MaxOceanJellyfish, high.OceanJellyfish);
        Assert.Equal(WidgetSettings.MaxOceanKelp, high.OceanKelp);
        Assert.Equal(WidgetSettings.MaxOceanBubbles, high.OceanBubbles);
        Assert.Equal(WidgetSettings.MaxOceanLightShafts, high.OceanLightShafts);
        Assert.Equal(WidgetSettings.MaxOceanShoalRate, high.OceanShoalRate);
        Assert.Equal(WidgetSettings.MaxOceanMantaRate, high.OceanMantaRate);

        var low = new WidgetSettings
        {
            OceanPlankton = -1,
            OceanJellyfish = -1,
            OceanKelp = -1,
            OceanBubbles = -1,
            OceanLightShafts = -1,
            OceanShoalRate = -1,
            OceanMantaRate = -1,
        };
        low.Normalize();

        Assert.Equal(WidgetSettings.MinOceanPlankton, low.OceanPlankton);
        Assert.Equal(WidgetSettings.MinOceanJellyfish, low.OceanJellyfish);
        Assert.Equal(WidgetSettings.MinOceanKelp, low.OceanKelp);
        Assert.Equal(WidgetSettings.MinOceanBubbles, low.OceanBubbles);
        Assert.Equal(WidgetSettings.MinOceanLightShafts, low.OceanLightShafts);
        Assert.Equal(WidgetSettings.MinOceanShoalRate, low.OceanShoalRate);
        Assert.Equal(WidgetSettings.MinOceanMantaRate, low.OceanMantaRate);
    }

    [Fact]
    public void Beat_amounts_are_clamped()
    {
        var settings = new WidgetSettings { BeatFlash = 250, BeatSensitivity = -5, BeatSparks = 101 };

        settings.Normalize();

        Assert.Equal(WidgetSettings.MaxBeatFlash, settings.BeatFlash);
        Assert.Equal(WidgetSettings.MinBeatSensitivity, settings.BeatSensitivity);
        Assert.Equal(WidgetSettings.MaxBeatSparks, settings.BeatSparks);
    }
}
