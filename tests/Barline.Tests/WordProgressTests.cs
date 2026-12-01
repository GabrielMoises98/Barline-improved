using Barline.Ui;
using Xunit;

namespace Barline.Tests;

/// <summary>
/// How fast a word lights up once it starts. Lighting it across its whole length only
/// finished as the next word began, which read as the highlight running a word behind.
/// </summary>
public class WordProgressTests
{
    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void A_long_word_is_fully_lit_shortly_after_it_starts()
    {
        // A one-second word, 200ms in: fully lit, not a fifth of the way.
        Assert.Equal(1d, LyricsTypography.WordProgress(Ms(1200), Ms(1000), Ms(2000)));
    }

    [Fact]
    public void A_word_is_unlit_before_it_starts()
    {
        Assert.Equal(0d, LyricsTypography.WordProgress(Ms(900), Ms(1000), Ms(2000)));
    }

    [Fact]
    public void A_word_shorter_than_the_light_up_still_finishes_before_the_next()
    {
        // 80ms word: fully lit by the time the next one starts.
        Assert.Equal(1d, LyricsTypography.WordProgress(Ms(1080), Ms(1000), Ms(1080)));
        Assert.Equal(0.5d, LyricsTypography.WordProgress(Ms(1040), Ms(1000), Ms(1080)), precision: 6);
    }

    [Fact]
    public void The_last_word_lights_up_at_the_same_pace()
    {
        Assert.Equal(1d, LyricsTypography.WordProgress(Ms(1100), Ms(1000), null), precision: 6);
    }
}
