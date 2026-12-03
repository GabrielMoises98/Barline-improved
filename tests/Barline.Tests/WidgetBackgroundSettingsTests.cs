using Barline.Settings;
using Xunit;

namespace Barline.Tests;

/// <summary>The background and effect settings survive a hand-edited settings file.</summary>
public class WidgetBackgroundSettingsTests
{
    [Fact]
    public void Out_of_range_background_values_are_clamped()
    {
        var settings = new WidgetSettings { BackgroundOpacity = 500, BackgroundReach = -3 };

        settings.Normalize();

        Assert.Equal(WidgetSettings.MaxBackgroundOpacity, settings.BackgroundOpacity);
        Assert.Equal(WidgetSettings.MinBackgroundReach, settings.BackgroundReach);
    }

    [Fact]
    public void An_unknown_background_falls_back_to_none()
    {
        var settings = new WidgetSettings { Background = (WidgetBackground)42 };

        settings.Normalize();

        Assert.Equal(WidgetBackground.None, settings.Background);
    }

    [Fact]
    public void Deep_space_amounts_are_clamped()
    {
        var settings = new WidgetSettings { StarBlackHoles = 9, StarAsteroids = -1, StarUfoRate = 99 };

        settings.Normalize();

        Assert.Equal(WidgetSettings.MaxStarBlackHoles, settings.StarBlackHoles);
        Assert.Equal(WidgetSettings.MinStarAsteroids, settings.StarAsteroids);
        Assert.Equal(WidgetSettings.MaxStarUfoRate, settings.StarUfoRate);
    }

    [Fact]
    public void Defaults_are_the_chosen_look()
    {
        var settings = new WidgetSettings();

        Assert.False(settings.VisualizerPeaks);
        Assert.True(settings.GlowBeatPulse);
        Assert.False(settings.CoverBeatBounce);
        Assert.True(settings.SongChangeAnimation);
        Assert.Equal(WidgetBackground.None, settings.Background);
        Assert.Equal(3, settings.StarGalaxies);
        Assert.Equal(4, settings.StarPulsars);
        Assert.Equal(15, settings.VisualizerOpacity);
    }
}
