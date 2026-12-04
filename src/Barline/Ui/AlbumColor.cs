using System.Windows.Media;

namespace Barline.Ui;

/// <summary>
/// The current album art's color, worked out once and read by everything that follows
/// the cover: the lyrics, the play controls, the title glow and the taskbar effects.
/// </summary>
/// <remarks>
/// Set by the widget whenever the art or the taskbar's theme changes, and read on the
/// same thread. Keeping it in one place means every reader sees the same cover at the
/// same moment, and the choice of what to draw when the cover has no color, or there is
/// no cover, is made here once rather than differently by each reader.
/// </remarks>
internal static class AlbumColor
{
    /// <summary>The lightness a black cover is drawn at by the effects: silver.</summary>
    private const double Silver = 0.65d;

    /// <summary>What the effects draw in with no cover color to be had: silver-white.</summary>
    private static readonly Color NoColor = ColorMath.FromHsl(0d, 0d, 0.85d);

    /// <summary>
    /// The cover's color, made readable against the taskbar. Null when the cover has no
    /// color worth using, and when there is no cover or it could not be read.
    /// </summary>
    public static Color? Art { get; private set; }

    /// <summary>
    /// The cover as a gray at its own lightness when it has no color worth using (black
    /// and white, gray, near-black or near-white). Null otherwise.
    /// </summary>
    public static Color? Gray { get; private set; }

    /// <summary>
    /// What a taskbar effect following the cover draws in: its color; for a colorless
    /// cover, white or silver by its lightness; and with no cover color at all, silver-white.
    /// Never null, so no effect falls back to anything else.
    /// </summary>
    public static Color ForEffects =>
        Art ?? (Gray is { } gray
            ? ColorMath.FromHsl(0d, 0d, Silver + ((1d - Silver) * ColorMath.ToHsl(gray).Lightness))
            : NoColor);

    /// <summary>Takes a new cover's color and gray. Returns whether the color changed.</summary>
    public static bool Set(Color? color, Color? gray)
    {
        Gray = gray;
        if (color == Art) return false;
        Art = color;
        return true;
    }
}
