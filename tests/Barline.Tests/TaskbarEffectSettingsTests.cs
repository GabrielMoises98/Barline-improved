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
    public void Beat_amounts_are_clamped()
    {
        var settings = new WidgetSettings { BeatFlash = 250, BeatSensitivity = -5, BeatSparks = 101 };

        settings.Normalize();

        Assert.Equal(WidgetSettings.MaxBeatFlash, settings.BeatFlash);
        Assert.Equal(WidgetSettings.MinBeatSensitivity, settings.BeatSensitivity);
        Assert.Equal(WidgetSettings.MaxBeatSparks, settings.BeatSparks);
    }
}
