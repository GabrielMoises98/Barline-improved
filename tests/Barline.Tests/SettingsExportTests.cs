using System.Text.Json;
using Barline.Settings;
using Xunit;

namespace Barline.Tests;

/// <summary>Exporting settings to a file and taking them back in.</summary>
public class SettingsExportTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new TolerantEnumConverterFactory() },
    };

    [Fact]
    public void An_export_reads_back_as_the_same_settings()
    {
        var original = new WidgetSettings
        {
            SkyStyle = SkyStyle.Blend,
            StarDensity = 12,
            CustomBarColor = "#FF8800",
        };

        var read = SettingsStore.ReadExport(JsonSerializer.Serialize(original, Options));

        Assert.NotNull(read);
        Assert.Equal(SkyStyle.Blend, read!.SkyStyle);
        Assert.Equal(original.StarDensity, read.StarDensity);
        Assert.Equal("#FF8800", read.CustomBarColor);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"name\": \"something else\"}")]
    [InlineData("[1, 2, 3]")]
    public void A_file_that_is_not_settings_is_refused(string json) =>
        Assert.Null(SettingsStore.ReadExport(json));

    [Fact]
    public void Taking_settings_keeps_what_belongs_to_this_computer()
    {
        var here = new WidgetSettings { DisplayId = "here", DisplayName = "Here", LastRunVersion = "2.6.0" };
        var there = new WidgetSettings
        {
            DisplayId = "there",
            DisplayName = "There",
            LastRunVersion = "1.0.0",
            SkyStyle = SkyStyle.Beat,
            WidgetFloat = !here.WidgetFloat,
        };

        SettingsStore.Take(there, here);

        Assert.Equal("here", here.DisplayId);
        Assert.Equal("Here", here.DisplayName);
        Assert.Equal("2.6.0", here.LastRunVersion);
        Assert.Equal(SkyStyle.Beat, here.SkyStyle);
        Assert.Equal(there.WidgetFloat, here.WidgetFloat);
    }
}
