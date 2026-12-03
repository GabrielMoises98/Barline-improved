using Barline.Lyrics;
using Barline.Shell;
using Xunit;

namespace Barline.Tests;

/// <summary>The word-by-word lyric is cut from the line itself, so it never reads wider than it is.</summary>
public class WordPiecesTests
{
    private static List<LyricWord> Words(params string[] words) =>
        words.Select(w => new LyricWord(TimeSpan.Zero, w)).ToList();

    [Fact]
    public void Syllables_are_not_spread_apart_with_spaces()
    {
        var pieces = OverlayWindow.WordPieces(
            "euro-pa-pa, euro-pa-pa",
            Words("euro-", "pa-", "pa,", "euro-", "pa-", "pa"),
            new LyricsAppearance());

        Assert.Equal("euro-pa-pa, euro-pa-pa", string.Concat(pieces));
        Assert.Equal(["euro-", "pa-", "pa, ", "euro-", "pa-", "pa"], pieces);
    }

    [Fact]
    public void Text_before_the_first_word_stays_with_it()
    {
        var pieces = OverlayWindow.WordPieces("(oh no)", Words("oh", "no)"), new LyricsAppearance());

        Assert.Equal(["(oh ", "no)"], pieces);
    }

    [Fact]
    public void Words_missing_from_the_line_fall_back_to_spaces()
    {
        var pieces = OverlayWindow.WordPieces("something else", Words("hello", "there"), new LyricsAppearance());

        Assert.Equal(["hello ", "there"], pieces);
    }
}
