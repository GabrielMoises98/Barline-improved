using Barline.Settings;
using Barline.Ui;
using Xunit;

namespace Barline.Tests;

/// <summary>
/// The sizing rule behind the visualizer: each bar is its set width in pixels, with
/// its set spacing between neighbors, and the row is exactly as long as that adds up
/// to. Nothing is fitted into a box or spread across a space.
/// </summary>
public class BarGeometryTests
{
    [Fact]
    public void The_defaults_are_the_original_three_pixel_bars_and_gaps()
    {
        Assert.Equal(3d, Visualizer.DefaultBarWidth);
        Assert.Equal(3d, Visualizer.DefaultBarGap);
        Assert.Equal(WidgetSettings.DefaultVisualizerBarWidth, (int)Visualizer.DefaultBarWidth);
        Assert.Equal(WidgetSettings.DefaultVisualizerBarSpacing, (int)Visualizer.DefaultBarGap);

        // Four of them: the shipped 21px row.
        Assert.Equal(21d, Visualizer.RowWidth(WidgetSettings.DefaultBarCount, 3d, 3d), precision: 10);
    }

    [Theory]
    [InlineData(1, 3d, 3d, 3d)]
    [InlineData(4, 3d, 3d, 21d)]
    [InlineData(20, 4d, 2d, 118d)]
    [InlineData(64, 2d, 1d, 191d)]
    [InlineData(10, 5d, 0d, 50d)]
    public void A_row_is_its_bars_plus_the_gaps_between_them(int count, double width, double gap, double expected)
    {
        Assert.Equal(expected, Visualizer.RowWidth(count, width, gap), precision: 10);
    }

    [Fact]
    public void More_bars_wider_bars_or_more_spacing_always_make_a_longer_row()
    {
        double baseline = Visualizer.RowWidth(10, 3d, 3d);

        Assert.True(Visualizer.RowWidth(11, 3d, 3d) > baseline);
        Assert.True(Visualizer.RowWidth(10, 4d, 3d) > baseline);
        Assert.True(Visualizer.RowWidth(10, 3d, 4d) > baseline);
    }

    [Fact]
    public void Out_of_range_hand_edits_are_pulled_back_rather_than_rejected()
    {
        var settings = new WidgetSettings
        {
            VisualizerBarCount = 400,
            VisualizerColor = VisualizerColorMode.AlbumArt,
            LyricsFadeMs = 99999,
            VisualizerGap = -5,
            VisualizerBarWidth = 500,
            VisualizerBarSpacing = -2,
            VisualizerHeight = 1,
        };

        settings.Normalize();

        Assert.Equal(WidgetSettings.MaxBarCount, settings.VisualizerBarCount);
        Assert.Equal(WidgetSettings.MaxLyricsFadeMs, settings.LyricsFadeMs);
        Assert.Equal(WidgetSettings.MinVisualizerGap, settings.VisualizerGap);
        Assert.Equal(WidgetSettings.MaxVisualizerBarWidth, settings.VisualizerBarWidth);
        Assert.Equal(WidgetSettings.MinVisualizerBarSpacing, settings.VisualizerBarSpacing);
        Assert.Equal(WidgetSettings.MinVisualizerHeight, settings.VisualizerHeight);

        // The rest of the file survives a bad value in one field.
        Assert.Equal(VisualizerColorMode.AlbumArt, settings.VisualizerColor);
    }
}
