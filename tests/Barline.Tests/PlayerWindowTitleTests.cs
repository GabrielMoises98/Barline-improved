using Barline.Media;
using Xunit;

namespace Barline.Tests;

/// <summary>Reading the track from Spotify's window title.</summary>
public class PlayerWindowTitleTests
{
    [Theory]
    [InlineData("Miracle Musical - Time Machine", "Miracle Musical", "Time Machine")]
    [InlineData("Daft Punk, Pharrell Williams - Get Lucky", "Daft Punk, Pharrell Williams", "Get Lucky")]
    [InlineData("The Beatles - Let It Be - Remastered 2009", "The Beatles", "Let It Be - Remastered 2009")]
    public void A_playing_title_gives_artist_and_track(string text, string artist, string title)
    {
        var named = PlayerWindowTitle.Parse(text);

        Assert.NotNull(named);
        Assert.Equal(artist, named.Value.Artist);
        Assert.Equal(title, named.Value.Title);
    }

    [Theory]
    [InlineData("Spotify Premium")]
    [InlineData("Spotify Free")]
    [InlineData("Spotify")]
    [InlineData(" - ")]
    [InlineData("")]
    public void Anything_else_is_not_a_track(string text) =>
        Assert.Null(PlayerWindowTitle.Parse(text));
}
