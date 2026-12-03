using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Barline.Lyrics;

namespace Barline.Ui;

/// <summary>
/// Turns a <see cref="LyricsAppearance"/> into the WPF properties that realize it.
/// </summary>
/// <remarks>
/// Shared so the floating panel and the inline display read the same appearance the
/// same way. They differ only in which parts apply — the inline display has no surface
/// of its own — and keeping the translation in one place is what stops the two drifting
/// into subtly different interpretations of the same preset.
/// </remarks>
internal static class LyricsTypography
{
    /// <summary>
    /// The current album art's color, made readable against the taskbar, or null when
    /// nothing with art is playing. Set by the widget whenever the art changes; the
    /// widget and the panel run on the same thread and read it when they restyle.
    /// </summary>
    public static Color? ArtColor { get; set; }

    /// <summary>
    /// The current album art as a gray at its own lightness when it has no color worth
    /// using (black and white, gray, near-black or near-white), so the taskbar effects
    /// can draw it in white or silver. Null when the art has a color, and when nothing
    /// with art is playing. Set alongside <see cref="ArtColor"/>.
    /// </summary>
    public static Color? ArtGray { get; set; }

    public static Color TextColor(LyricsAppearance appearance) =>
        appearance.TextColorFromArt && ArtColor is { } art
            ? art
            : Parse(appearance.TextColor, Colors.White);

    /// <summary>The text color at the opacity an unsung word is drawn with.</summary>
    public static Color UnsungColor(LyricsAppearance appearance)
    {
        var color = TextColor(appearance);

        return Color.FromArgb(
            (byte)Math.Round(255d * Math.Clamp(appearance.UnsungOpacity, 0d, 1d)),
            color.R,
            color.G,
            color.B);
    }

    public static Color EffectColor(LyricsAppearance appearance) =>
        appearance.EffectColorFromArt && ArtColor is { } art
            ? art
            : string.IsNullOrWhiteSpace(appearance.EffectColor)
            ? TextColor(appearance)
            : Parse(appearance.EffectColor, TextColor(appearance));

    /// <summary>
    /// Applies type to a line. The fallback chain keeps a preset naming a font the
    /// machine does not have from rendering in whatever WPF picks by default.
    /// </summary>
    public static void ApplyFont(TextBlock line, LyricsAppearance appearance)
    {
        line.FontFamily = new FontFamily(
            $"{appearance.FontFamily}, Segoe UI Variable Display, Segoe UI");

        line.FontSize = appearance.FontSize;
        line.FontWeight = Weight(appearance.FontWeight);
        line.FontStyle = appearance.Italic ? FontStyles.Italic : FontStyles.Normal;

        // Line height tracks the type, or a larger size would clip against a height
        // set for a smaller one.
        line.LineHeight = Math.Round(appearance.FontSize * 1.3d);
    }

    public static FontWeight Weight(string name) => name?.ToLowerInvariant() switch
    {
        "normal" or "regular" => FontWeights.Normal,
        "bold" => FontWeights.Bold,
        _ => FontWeights.SemiBold,
    };

    /// <summary>The effect to hang behind the text, or null for none.</summary>
    /// <remarks>
    /// Always applied to a static copy of the line rather than to the live text: the
    /// word highlight changes every frame, and an effect on it would be re-rendered
    /// every frame with it.
    /// </remarks>
    public static Effect? BuildEffect(LyricsAppearance appearance) => appearance.Effect switch
    {
        LyricsEffect.Glow => new BlurEffect
        {
            Radius = Math.Max(1d, appearance.EffectRadius),
            KernelType = KernelType.Gaussian,
        },
        _ => null,
    };

    /// <summary>
    /// Sets a glow layer for a beat level: bigger and brighter as the bass hits, smaller
    /// and dimmer between hits. Null puts it back to the style's own steady glow.
    /// </summary>
    public static void Pulse(UIElement halo, LyricsAppearance appearance, double? level)
    {
        double radius = Math.Max(1d, appearance.EffectRadius);

        if (halo.Effect is BlurEffect blur)
            blur.Radius = level is { } l ? Math.Max(1d, radius * (0.6d + (0.9d * l))) : radius;

        halo.Opacity = level is { } v ? 0.45d + (0.55d * v) : 1d;
    }

    /// <summary>
    /// How long a word takes to go from unsung to sung once it starts. Short, so a word
    /// is lit while it is being sung rather than only as the next one begins.
    /// </summary>
    public static readonly TimeSpan WordLightUp = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// How far ahead of a line's start to switch to it: long enough for its fade to have
    /// finished as it begins, so the first word is on screen when it is sung instead of
    /// arriving mid-word. The previous line's last word gives way to it if they overlap.
    /// </summary>
    /// <remarks>
    /// The whole fade for every style: out-then-in shows the new line only for its second
    /// half, and a crossfade or slide is only fully in at the end. A small margin on top
    /// covers the widget checking for a new line ten times a second.
    /// </remarks>
    public static TimeSpan LineLead(Settings.WidgetSettings settings) =>
        TimeSpan.FromMilliseconds((settings.LyricsFadeEnabled ? settings.LyricsFadeMs : 0) + 60);

    /// <summary>How far into lighting up a word is, 0..1, at a position.</summary>
    /// <remarks>
    /// Never longer than the word itself, so a fast run of words still finishes each one
    /// before the next starts.
    /// </remarks>
    public static double WordProgress(TimeSpan position, TimeSpan start, TimeSpan? next)
    {
        double span = WordLightUp.TotalSeconds;
        if (next is { } following) span = Math.Min(span, (following - start).TotalSeconds);

        return span <= 0d ? 1d : Math.Clamp((position - start).TotalSeconds / span, 0d, 1d);
    }

    public static string Present(string text, LyricsAppearance appearance) =>
        appearance.Lowercase ? text.ToLowerInvariant() : text;

    /// <summary>Reads <c>#RRGGBB</c> or <c>#AARRGGBB</c>, falling back rather than throwing.</summary>
    public static Color Parse(string? value, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;

        try
        {
            var parsed = ColorConverter.ConvertFromString(value.Trim());
            return parsed is Color color ? color : fallback;
        }
        catch
        {
            // A hand-edited preset with a typo should look wrong, not crash.
            return fallback;
        }
    }

    public static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}
