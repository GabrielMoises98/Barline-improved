using System.Text.Json.Serialization;
using Barline.Lyrics;

namespace Barline.Settings;

/// <summary>
/// Where the visualizer's bar color comes from.
/// </summary>
/// <remarks>
/// Serialized by name, not by number, so the file stays readable and reordering
/// this enum can never silently repoint an existing setting.
/// </remarks>
internal enum VisualizerColorMode
{
    /// <summary>
    /// The built-in theme color — white on the dark taskbar, a medium gray on the
    /// light one. The only mode that needs no legibility correction, because both
    /// values are chosen against the taskbar material by hand.
    /// </summary>
    Default,

    /// <summary>The user's Windows accent color, corrected for legibility.</summary>
    SystemAccent,

    /// <summary>A fixed color from <see cref="WidgetSettings.CustomBarColor"/>.</summary>
    Custom,

    /// <summary>The dominant hue of the current album art, corrected for legibility.</summary>
    AlbumArt,
}

/// <summary>What the panel does while the pointer is over it.</summary>
/// <remarks>
/// The panel passes clicks through, so it never blocks anything — but it can still sit
/// on top of something you are trying to read.
/// </remarks>
internal enum LyricsHoverBehavior
{
    /// <summary>Stay as it is.</summary>
    None,

    /// <summary>Fade most of the way out, so what is underneath can be read through it.</summary>
    Fade,

    /// <summary>Get out of the way entirely until the pointer leaves.</summary>
    Hide,
}

/// <summary>How one lyric line gives way to the next.</summary>
internal enum LyricsFadeStyle
{
    /// <summary>The old line fades out, then the new one fades in.</summary>
    Sequential,

    /// <summary>The old line fades out while the new one fades in over it.</summary>
    Crossfade,

    /// <summary>
    /// The new line rises in from below and comes into focus while the old one drifts
    /// up, blurs and fades.
    /// </summary>
    Slide,
}

/// <summary>Where the visualizer bars sit in the widget.</summary>
internal enum VisualizerPlacement
{
    /// <summary>In the fixed zone at the end of the widget, the shipped layout.</summary>
    Fixed,

    /// <summary>
    /// Straight after whatever text is showing — the lyric, or the title and artist —
    /// separated from it by <see cref="WidgetSettings.VisualizerGap"/>.
    /// </summary>
    AfterText,

    /// <summary>
    /// Spread across the whole widget, drawn behind the cover and the text.
    /// </summary>
    Behind,
}

/// <summary>Which end of the widget a row of bars behind it starts from.</summary>
internal enum VisualizerAlignment
{
    Left,
    Center,
    Right,
}

/// <summary>Which way the bars grow from rest.</summary>
internal enum VisualizerGrowth
{
    /// <summary>Out from the middle, both ways at once.</summary>
    Center,

    /// <summary>Up from a fixed bottom edge.</summary>
    Up,

    /// <summary>Down from a fixed top edge.</summary>
    Down,
}

/// <summary>What is drawn behind the widget, over the taskbar.</summary>
internal enum WidgetBackground
{
    /// <summary>Nothing: the taskbar shows through.</summary>
    None,

    /// <summary>A wash of the cover's color, fading out to the right.</summary>
    ArtGradient,

    /// <summary>The cover itself, heavily blurred, fading out to the right.</summary>
    BlurredCover,
}

/// <summary>What is drawn across the whole taskbar when the taskbar effect is on.</summary>
internal enum SkyStyle
{
    /// <summary>The night sky: stars, constellations and deep space, drifting with the music.</summary>
    Stars,

    /// <summary>
    /// A light show that hits with the beat: flashes, shockwaves, sparks and streaks of
    /// light, with the spectrum glowing along the bottom edge.
    /// </summary>
    Beat,

    /// <summary>The night sky, turning into the beat effect whenever the kick gets fast and heavy.</summary>
    Blend = 4,

    /// <summary>The deep sea on its own: glowing plankton, jellyfish, a passing shoal, bubbles and kelp.</summary>
    Ocean = 5,
}

/// <summary>What <see cref="SkyStyle.Blend"/> mixes the beat effect over.</summary>
internal enum BlendBackdrop
{
    /// <summary>The night sky, with all of the Star settings.</summary>
    Space,

    /// <summary>The deep sea, with all of the Ocean settings.</summary>
    Ocean,
}

/// <summary>
/// User settings, persisted as JSON. A plain mutable model: it is the shape of the
/// file, and later the backing object for the settings window.
/// </summary>
/// <remarks>
/// Every property must have a usable default, because a missing or malformed file
/// is a normal condition (first run, hand-edited mistake) and must never stop the
/// widget from starting. Mutate only through <see cref="SettingsStore.Update"/>, so
/// saving and change notification cannot drift apart from the value.
/// </remarks>
internal sealed class WidgetSettings
{
    /// <summary>
    /// Schema version, for migrating files written by older builds. Bump it only
    /// when an existing property changes meaning — adding a property does not need
    /// a bump, since absent values fall back to the defaults here.
    /// </summary>
    public int Version { get; set; } = CurrentVersion;

    /// <summary>Version 2 collapsed the two lyric appearances into one style.</summary>
    public const int CurrentVersion = 2;

    public VisualizerColorMode VisualizerColor { get; set; } = VisualizerColorMode.AlbumArt;

    /// <summary>
    /// Color for <see cref="VisualizerColorMode.Custom"/>, as <c>#RRGGBB</c>.
    /// </summary>
    /// <remarks>
    /// Still corrected for legibility against the taskbar, so a color picked here
    /// is a request for a hue rather than for exact bytes.
    /// </remarks>
    public string? CustomBarColor { get; set; }

    /// <summary>
    /// Whether the bars are drawn at all. Previously in-memory only, so turning the
    /// visualizer off did not survive a restart.
    /// </summary>
    public bool VisualizerEnabled { get; set; } = true;

    /// <summary>
    /// Whether to look up lyrics for what is playing.
    /// </summary>
    /// <remarks>
    /// On by default in this build, by the owner's choice. A lookup sends the track's
    /// title and artist to lrclib.net, a third-party service; the shipped app left this
    /// off so that never happened without being asked.
    /// </remarks>
    public bool LyricsEnabled { get; set; } = true;

    /// <summary>
    /// The whole lyric style: where lyrics are shown, and how they look there.
    /// </summary>
    /// <remarks>
    /// Edited directly by the settings window; a preset is a named copy of it rather
    /// than a separate source of truth.
    /// </remarks>
    /// <remarks>
    /// Named for the built-in it is a copy of, rather than left as "Custom", so a fresh
    /// install starts on a design that has a counterpart in the other display mode.
    /// The panel is the default because it is a window of its own: it can be placed
    /// and sized, and it carries a surface, so a first look shows what the styling
    /// actually does rather than one line squeezed into the widget's slot.
    /// </remarks>
    public LyricsAppearance LyricsStyle { get; set; } = StartingStyle();

    /// <summary>
    /// The lyric style a fresh install starts with: small lowercase lyrics in the widget,
    /// with a glow taken from the album art.
    /// </summary>
    /// <remarks>
    /// Built from the shipped default rather than written out whole, so any field this
    /// does not mention keeps that default.
    /// </remarks>
    internal static LyricsAppearance StartingStyle()
    {
        var style = LyricsAppearance.Default();

        style.Name = "Custom";
        style.Display = LyricsDisplayMode.Inline;
        style.Position = LyricsPanelPosition.AboveWidget;
        style.CustomX = 50;
        style.CustomY = 70;
        style.PanelWidth = 260;
        style.PanelHeight = 100;
        style.FontFamily = "Segoe UI Variable Small";
        style.FontSize = 12;
        style.FontWeight = "Normal";
        style.Lowercase = true;
        style.Italic = false;
        style.TextColor = "#FFFFFF";
        style.TextColorFromArt = false;
        style.EffectColorFromArt = true;
        style.EffectPulse = false;
        style.UnsungOpacity = 0.06;
        style.Effect = LyricsEffect.Glow;
        style.EffectRadius = 8;
        style.EffectColor = string.Empty;
        style.Background = LyricsBackground.None;
        style.BackgroundColor = "#2C2C2C";
        style.BackgroundOpacity = 0.72;
        style.CornerRadius = 8;

        return style;
    }

    /// <summary>What the panel does when the pointer is over it.</summary>
    /// <remarks>
    /// Not part of the style, and so not carried by a preset: it is a preference about
    /// how the panel should get out of your way, not a description of a look.
    /// </remarks>
    public LyricsHoverBehavior LyricsHover { get; set; } = LyricsHoverBehavior.Fade;

    /// <summary>
    /// Whether the panel lights each word as it is sung, or the whole line at once.
    /// </summary>
    /// <remarks>
    /// LRCLIB's word-timed files give real per-word timing for most tracks; where a
    /// track has none it is estimated from the line. Like the hover behavior, it is a
    /// preference rather than a look, so presets leave it alone. On by default here.
    /// </remarks>
    public bool LyricsWordByWord { get; set; } = true;

    /// <summary>
    /// Whether a lyric in the widget shrinks, from the style's font size downward, until
    /// the whole line fits in the space it has.
    /// </summary>
    public bool LyricsShrinkToFit { get; set; } = true;

    /// <summary>
    /// Shifts lyric timing, in milliseconds: positive shows lines and words later, to
    /// make up for a player or audio device that reports its position early.
    /// </summary>
    public int LyricsOffsetMs { get; set; } = 0;

    public const int MinLyricsOffsetMs = -2000;
    public const int MaxLyricsOffsetMs = 2000;

    /// <summary>
    /// Whether a widget lyric of two or more words is split over two balanced lines
    /// whenever two lines fit, rather than kept on one.
    /// </summary>
    public bool LyricsPreferTwoLines { get; set; } = true;

    /// <summary>Whether a lyric fades out and the next one fades in when the line changes.</summary>
    public bool LyricsFadeEnabled { get; set; } = true;

    /// <summary>Whether the fade runs out-then-in or as a crossfade.</summary>
    public LyricsFadeStyle LyricsFadeStyle { get; set; } = LyricsFadeStyle.Slide;

    /// <summary>Length of the whole line change, out and back in, in milliseconds.</summary>
    public int LyricsFadeMs { get; set; } = 500;

    public const int DefaultLyricsFadeMs = 300;
    public const int MinLyricsFadeMs = 50;
    public const int MaxLyricsFadeMs = 1500;

    /// <summary>
    /// Whether the widget's contents gently float up and down, like they are hovering
    /// over the taskbar.
    /// </summary>
    public bool WidgetFloat { get; set; } = true;

    /// <summary>
    /// Where the play controls appear on hover: their fixed spot at the end, or straight
    /// after the title, the same gap away as bars that follow the text.
    /// </summary>
    public VisualizerPlacement ControlsPlacement { get; set; } = VisualizerPlacement.AfterText;

    /// <summary>Color the play controls from the album cover rather than the theme.</summary>
    public bool ControlsArtColor { get; set; } = true;

    /// <summary>A soft glow around the song title and artist, in the cover's color.</summary>
    public bool TitleGlow { get; set; } = true;

    /// <summary>A soft glow around the album cover, in its own color.</summary>
    public bool CoverGlow { get; set; } = true;

    /// <summary>How far the title and cover glows spread, in logical pixels.</summary>
    public int GlowSize { get; set; } = 14;

    public const int DefaultGlowSize = 10;
    public const int MinGlowSize = 2;
    public const int MaxGlowSize = 30;

    /// <summary>How strong the title and cover glows are, as a percentage.</summary>
    public int GlowStrength { get; set; } = 65;

    public const int DefaultGlowStrength = 40;

    /// <summary>The title and cover glows swell with the bass.</summary>
    public bool GlowBeatPulse { get; set; } = true;

    /// <summary>
    /// A copy run from a folder installs a new GitHub release on its own and restarts
    /// into it. Off, it only says one is out.
    /// </summary>
    public bool AutoInstallUpdates { get; set; } = true;

    /// <summary>The cover gives a small bounce on each beat.</summary>
    public bool CoverBeatBounce { get; set; } = false;

    /// <summary>The cover and title animate in when the song changes.</summary>
    public bool SongChangeAnimation { get; set; } = true;

    /// <summary>A small marker holds at each bar's peak and falls back slowly.</summary>
    public bool VisualizerPeaks { get; set; } = false;

    /// <summary>What is drawn behind the widget.</summary>
    public WidgetBackground Background { get; set; } = WidgetBackground.None;

    /// <summary>How strong the background is, as a percentage.</summary>
    public int BackgroundOpacity { get; set; } = 50;

    public const int MinBackgroundOpacity = 5;
    public const int MaxBackgroundOpacity = 100;

    /// <summary>How wide the background reaches before fading out, as a percentage of the widget.</summary>
    public int BackgroundReach { get; set; } = 75;

    public const int MinBackgroundReach = 20;
    public const int MaxBackgroundReach = 100;

    /// <summary>A night sky of stars across the whole taskbar, reacting to the music.</summary>
    public bool StarfieldEnabled { get; set; } = true;

    /// <summary>Stars per 100 logical pixels of taskbar.</summary>
    public int StarDensity { get; set; } = 5;

    public const int MinStarDensity = 1;
    public const int MaxStarDensity = 15;

    /// <summary>How much the stars react to the music, as a percentage.</summary>
    public int StarReactivity { get; set; } = 70;

    public const int MinStarReactivity = 0;
    public const int MaxStarReactivity = 100;

    /// <summary>How bright the sky is overall, as a percentage.</summary>
    public int StarBrightness { get; set; } = 80;

    public const int MinStarBrightness = 10;
    public const int MaxStarBrightness = 100;

    /// <summary>Constellations that trace themselves in, glow with the beat, and drift away.</summary>
    public bool StarConstellations { get; set; } = true;

    /// <summary>Shooting stars, more often on strong beats.</summary>
    public bool StarShootingStars { get; set; } = true;

    /// <summary>Faint nebula clouds in the cover's color that breathe with the bass.</summary>
    public bool StarNebula { get; set; } = true;

    /// <summary>Tint the stars with the cover's color.</summary>
    public bool StarArtTint { get; set; } = true;

    /// <summary>A galaxy, a black hole, a pulsar, supernovas, asteroids, comets, satellites and the odd UFO.</summary>
    public bool StarSpaceObjects { get; set; } = true;

    /// <summary>Spiral galaxies in the sky.</summary>
    public int StarGalaxies { get; set; } = 3;

    public const int MinStarGalaxies = 0;
    public const int MaxStarGalaxies = 3;

    /// <summary>Black holes in the sky.</summary>
    public int StarBlackHoles { get; set; } = 1;

    public const int MinStarBlackHoles = 0;
    public const int MaxStarBlackHoles = 3;

    /// <summary>Pulsars in the sky.</summary>
    public int StarPulsars { get; set; } = 4;

    public const int MinStarPulsars = 0;
    public const int MaxStarPulsars = 4;

    /// <summary>Asteroids drifting across the sky.</summary>
    public int StarAsteroids { get; set; } = 4;

    public const int MinStarAsteroids = 0;
    public const int MaxStarAsteroids = 15;

    /// <summary>Supernovas per 10 minutes.</summary>
    public int StarSupernovaRate { get; set; } = 9;

    public const int MinStarSupernovaRate = 0;
    public const int MaxStarSupernovaRate = 30;

    /// <summary>Comets per 10 minutes.</summary>
    public int StarCometRate { get; set; } = 10;

    public const int MinStarCometRate = 0;
    public const int MaxStarCometRate = 30;

    /// <summary>Satellites per 10 minutes.</summary>
    public int StarSatelliteRate { get; set; } = 10;

    public const int MinStarSatelliteRate = 0;
    public const int MaxStarSatelliteRate = 30;

    /// <summary>UFOs per 10 minutes.</summary>
    public int StarUfoRate { get; set; } = 3;

    public const int MinStarUfoRate = 0;
    public const int MaxStarUfoRate = 15;

    /// <summary>
    /// Which effect the taskbar shows. Reactivity, brightness and the cover's color apply
    /// to all of them; the rest of the Star settings only to the night sky, the Ocean ones
    /// only to the sea, and the Beat ones only to the beat effect.
    /// </summary>
    public SkyStyle SkyStyle { get; set; } = SkyStyle.Stars;

    /// <summary>
    /// What Blend mixes the beat effect over: the night sky, with the Star settings, or the
    /// sea, with the Ocean ones.
    /// </summary>
    public BlendBackdrop BlendBackdrop { get; set; } = BlendBackdrop.Space;

    // ---- The deep sea ------------------------------------------------------
    //
    // For Ocean, and for Blend over the ocean. Zero turns each one off. The defaults are
    // the amounts the sea was first drawn with, on a 1920-pixel taskbar.

    /// <summary>Specks of glowing plankton per 100 logical pixels.</summary>
    public int OceanPlankton { get; set; } = 6;

    public const int MinOceanPlankton = 0;
    public const int MaxOceanPlankton = 15;

    /// <summary>Jellyfish hanging in the empty stretches of the taskbar.</summary>
    public int OceanJellyfish { get; set; } = 3;

    public const int MinOceanJellyfish = 0;
    public const int MaxOceanJellyfish = 6;

    /// <summary>Clumps of kelp along the bottom edge.</summary>
    public int OceanKelp { get; set; } = 3;

    public const int MinOceanKelp = 0;
    public const int MaxOceanKelp = 8;

    /// <summary>How lively the trickle of bubbles is, as a percentage.</summary>
    public int OceanBubbles { get; set; } = 50;

    public const int MinOceanBubbles = 0;
    public const int MaxOceanBubbles = 100;

    /// <summary>Shafts of light falling in from the surface.</summary>
    public int OceanLightShafts { get; set; } = 4;

    public const int MinOceanLightShafts = 0;
    public const int MaxOceanLightShafts = 10;

    /// <summary>Shoals per 10 minutes.</summary>
    public int OceanShoalRate { get; set; } = 14;

    public const int MinOceanShoalRate = 0;
    public const int MaxOceanShoalRate = 30;

    /// <summary>Manta rays per 10 minutes.</summary>
    public int OceanMantaRate { get; set; } = 3;

    public const int MinOceanMantaRate = 0;
    public const int MaxOceanMantaRate = 15;

    /// <summary>How strongly the taskbar flashes on the kick, as a percentage. Zero turns flashes off.</summary>
    public int BeatFlash { get; set; } = 50;

    public const int MinBeatFlash = 0;
    public const int MaxBeatFlash = 100;

    /// <summary>How readily a beat is heard, as a percentage.</summary>
    public int BeatSensitivity { get; set; } = 50;

    public const int MinBeatSensitivity = 0;
    public const int MaxBeatSensitivity = 100;

    /// <summary>Shockwaves that race out from the widget on each kick.</summary>
    public bool BeatShockwaves { get; set; } = true;

    /// <summary>How many sparks each beat throws, as a percentage. Zero turns them off.</summary>
    public int BeatSparks { get; set; } = 60;

    public const int MinBeatSparks = 0;
    public const int MaxBeatSparks = 100;

    /// <summary>Streaks of light that fly along the taskbar with the hats and snares.</summary>
    public bool BeatStreaks { get; set; } = true;

    /// <summary>The spectrum glowing up from the bottom edge of the taskbar.</summary>
    public bool BeatSpectrum { get; set; } = true;

    public const int MinGlowStrength = 5;
    public const int MaxGlowStrength = 100;

    /// <summary>Where the bars sit: their fixed zone, or straight after the text.</summary>
    public VisualizerPlacement VisualizerPlacement { get; set; } = VisualizerPlacement.Behind;

    /// <summary>
    /// Space between the end of the text and the bars, in logical pixels, when they
    /// follow the text.
    /// </summary>
    public int VisualizerGap { get; set; } = 10;

    /// <summary>Width of each bar, in logical pixels.</summary>
    public int VisualizerBarWidth { get; set; } = 10;

    public const int DefaultVisualizerBarWidth = 3;
    public const int MinVisualizerBarWidth = 1;
    public const int MaxVisualizerBarWidth = 20;

    /// <summary>Space between neighboring bars, in logical pixels.</summary>
    public int VisualizerBarSpacing { get; set; } = 3;

    public const int DefaultVisualizerBarSpacing = 3;
    public const int MinVisualizerBarSpacing = 0;
    public const int MaxVisualizerBarSpacing = 16;

    /// <summary>How tall a bar gets at full level, in logical pixels.</summary>
    public int VisualizerHeight { get; set; } = 40;

    public const int DefaultVisualizerHeight = 18;
    public const int MinVisualizerHeight = 8;
    public const int MaxVisualizerHeight = 40;

    /// <summary>How opaque the bars are, as a percentage.</summary>
    public int VisualizerOpacity { get; set; } = 15;

    public const int MinVisualizerOpacity = 10;
    public const int MaxVisualizerOpacity = 100;

    /// <summary>
    /// How rounded the bar ends are, as a percentage of fully round: 0 is square.
    /// </summary>
    public int VisualizerCornerRadius { get; set; } = 0;

    public const int MinVisualizerCornerRadius = 0;
    public const int MaxVisualizerCornerRadius = 100;

    /// <summary>
    /// Behind the widget, size the row to the text: enough bars to reach the end of the
    /// lyric or title, plus one, up to <see cref="VisualizerBarCount"/>.
    /// </summary>
    public bool VisualizerMatchText { get; set; } = true;

    /// <summary>Where a row of bars behind the widget sits: from the left, middle or right.</summary>
    public VisualizerAlignment VisualizerAlignment { get; set; } = VisualizerAlignment.Left;

    /// <summary>
    /// How strongly bar heights are spread apart, in tenths: 10 is none, 16 the default,
    /// 30 strong.
    /// </summary>
    public int VisualizerContrast { get; set; } = 16;

    public const int DefaultVisualizerContrast = 16;
    public const int MinVisualizerContrast = 10;
    public const int MaxVisualizerContrast = 30;

    /// <summary>Which way the bars grow.</summary>
    public VisualizerGrowth VisualizerGrowth { get; set; } = VisualizerGrowth.Up;

    public const int DefaultVisualizerGap = 8;
    public const int MinVisualizerGap = 0;
    public const int MaxVisualizerGap = 48;

    /// <summary>
    /// The display whose taskbar the widget rides, or null to follow the primary.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Stored as the monitor's device path rather than as "display 2", because the
    /// numbering is a slot: reconnect two screens the other way round and the numbers
    /// swap under a setting that has not changed. The device path comes from the
    /// monitor's EDID and stays put.
    /// </para>
    /// <para>
    /// A value naming a display that is not connected is a normal condition rather
    /// than a broken file, so it is never cleared. The widget falls back to the primary
    /// taskbar and takes the choice up again when the monitor comes back, which is what
    /// a docked laptop does twice a day.
    /// </para>
    /// </remarks>
    public string? DisplayId { get; set; }

    /// <summary>
    /// What that display was called when it was chosen.
    /// </summary>
    /// <remarks>
    /// Cosmetic, and deliberately not the identity. It exists so the settings window
    /// can say which display is missing rather than showing a device path, and so the
    /// file stays legible to somebody reading it. A live name always wins over it.
    /// </remarks>
    public string? DisplayName { get; set; }

    /// <summary>
    /// The app version that ran last, so an update can be noticed the run after it.
    /// </summary>
    /// <remarks>
    /// Written on every start where it differs, which on an ordinary run is never.
    /// Absent means a file written before this existed, or a first run: both are read
    /// as no update rather than as one, since a version nobody recorded cannot be shown
    /// to have changed.
    /// </remarks>
    public string? LastRunVersion { get; set; }

    /// <summary>The bar count when nothing says otherwise, and the shipped design.</summary>
    public const int DefaultBarCount = 4;

    /// <summary>
    /// Narrowest and widest bar counts on offer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each bar adds its own width and spacing to the row, so the count is limited by
    /// how long a row is useful rather than by any box it must fit.
    /// </para>
    /// <para>
    /// Past about 24, the lowest bands are narrower than one bin of the 4096-point
    /// transform. They read the amplitude at their own center frequency, interpolated
    /// between bins, so they still differ, though they are estimates.
    /// </para>
    /// </remarks>
    public const int MinBarCount = 1;
    public const int MaxBarCount = 64;

    /// <summary>
    /// How many bars the visualizer draws. Bars share a fixed width and ink budget,
    /// so this trades detail for thickness and never widens the widget.
    /// </summary>
    public int VisualizerBarCount { get; set; } = 23;

    /// <summary>
    /// Whether anything here is a paid feature.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The single answer to "is this settings object asking for something the build may
    /// not be licensed for". A new paid feature adds one clause here, and everything
    /// that has to notice one, including <see cref="SettingsStore.Update"/>, notices it
    /// through this rather than through a list of its own.
    /// </para>
    /// <para>
    /// Deliberately a bool rather than a set of flags. Nothing needs to know *which*
    /// paid value is present, because the only two operations are "remove them all",
    /// which <see cref="PremiumSettings.Strip"/> already does, and "is there one".
    /// </para>
    /// </remarks>
    [JsonIgnore]
    public bool UsesPremium =>
        VisualizerBarCount > DefaultBarCount
        || VisualizerColor == VisualizerColorMode.AlbumArt
        || LyricsStyle.UsesPremium;

    /// <summary>
    /// Forces hand-edited values back into range, and folds an older file forward.
    /// </summary>
    /// <remarks>
    /// The file is documented as safe to edit, so out-of-range values are an
    /// expected input rather than a corrupt one. Clamping beats rejecting the whole
    /// file: a mistyped bar count should not also discard the user's color.
    /// </remarks>
    public void Normalize()
    {
        MigrateLyricsStyle();

        VisualizerBarCount = Math.Clamp(VisualizerBarCount, MinBarCount, MaxBarCount);
        LyricsFadeMs = Math.Clamp(LyricsFadeMs, MinLyricsFadeMs, MaxLyricsFadeMs);
        LyricsOffsetMs = Math.Clamp(LyricsOffsetMs, MinLyricsOffsetMs, MaxLyricsOffsetMs);
        VisualizerGap = Math.Clamp(VisualizerGap, MinVisualizerGap, MaxVisualizerGap);
        VisualizerBarWidth = Math.Clamp(VisualizerBarWidth, MinVisualizerBarWidth, MaxVisualizerBarWidth);
        VisualizerBarSpacing = Math.Clamp(VisualizerBarSpacing, MinVisualizerBarSpacing, MaxVisualizerBarSpacing);
        VisualizerHeight = Math.Clamp(VisualizerHeight, MinVisualizerHeight, MaxVisualizerHeight);
        VisualizerOpacity = Math.Clamp(VisualizerOpacity, MinVisualizerOpacity, MaxVisualizerOpacity);
        GlowSize = Math.Clamp(GlowSize, MinGlowSize, MaxGlowSize);
        GlowStrength = Math.Clamp(GlowStrength, MinGlowStrength, MaxGlowStrength);
        BackgroundOpacity = Math.Clamp(BackgroundOpacity, MinBackgroundOpacity, MaxBackgroundOpacity);
        BackgroundReach = Math.Clamp(BackgroundReach, MinBackgroundReach, MaxBackgroundReach);
        if (!Enum.IsDefined(Background)) Background = WidgetBackground.None;
        StarDensity = Math.Clamp(StarDensity, MinStarDensity, MaxStarDensity);
        StarReactivity = Math.Clamp(StarReactivity, MinStarReactivity, MaxStarReactivity);
        StarBrightness = Math.Clamp(StarBrightness, MinStarBrightness, MaxStarBrightness);
        StarGalaxies = Math.Clamp(StarGalaxies, MinStarGalaxies, MaxStarGalaxies);
        StarBlackHoles = Math.Clamp(StarBlackHoles, MinStarBlackHoles, MaxStarBlackHoles);
        StarPulsars = Math.Clamp(StarPulsars, MinStarPulsars, MaxStarPulsars);
        StarAsteroids = Math.Clamp(StarAsteroids, MinStarAsteroids, MaxStarAsteroids);
        StarSupernovaRate = Math.Clamp(StarSupernovaRate, MinStarSupernovaRate, MaxStarSupernovaRate);
        StarCometRate = Math.Clamp(StarCometRate, MinStarCometRate, MaxStarCometRate);
        StarSatelliteRate = Math.Clamp(StarSatelliteRate, MinStarSatelliteRate, MaxStarSatelliteRate);
        StarUfoRate = Math.Clamp(StarUfoRate, MinStarUfoRate, MaxStarUfoRate);
        if (!Enum.IsDefined(SkyStyle)) SkyStyle = SkyStyle.Stars;
        if (!Enum.IsDefined(BlendBackdrop)) BlendBackdrop = BlendBackdrop.Space;
        OceanPlankton = Math.Clamp(OceanPlankton, MinOceanPlankton, MaxOceanPlankton);
        OceanJellyfish = Math.Clamp(OceanJellyfish, MinOceanJellyfish, MaxOceanJellyfish);
        OceanKelp = Math.Clamp(OceanKelp, MinOceanKelp, MaxOceanKelp);
        OceanBubbles = Math.Clamp(OceanBubbles, MinOceanBubbles, MaxOceanBubbles);
        OceanLightShafts = Math.Clamp(OceanLightShafts, MinOceanLightShafts, MaxOceanLightShafts);
        OceanShoalRate = Math.Clamp(OceanShoalRate, MinOceanShoalRate, MaxOceanShoalRate);
        OceanMantaRate = Math.Clamp(OceanMantaRate, MinOceanMantaRate, MaxOceanMantaRate);
        BeatFlash = Math.Clamp(BeatFlash, MinBeatFlash, MaxBeatFlash);
        BeatSensitivity = Math.Clamp(BeatSensitivity, MinBeatSensitivity, MaxBeatSensitivity);
        BeatSparks = Math.Clamp(BeatSparks, MinBeatSparks, MaxBeatSparks);
        VisualizerContrast = Math.Clamp(VisualizerContrast, MinVisualizerContrast, MaxVisualizerContrast);
        VisualizerCornerRadius = Math.Clamp(VisualizerCornerRadius, MinVisualizerCornerRadius, MaxVisualizerCornerRadius);
        if (!Enum.IsDefined(VisualizerGrowth)) VisualizerGrowth = VisualizerGrowth.Center;
        if (!Enum.IsDefined(VisualizerAlignment)) VisualizerAlignment = VisualizerAlignment.Center;

        if (!Enum.IsDefined(VisualizerPlacement)) VisualizerPlacement = VisualizerPlacement.Fixed;

        // Only fixed and after-text mean anything for the controls.
        if (ControlsPlacement != VisualizerPlacement.AfterText) ControlsPlacement = VisualizerPlacement.Fixed;
        if (!Enum.IsDefined(LyricsFadeStyle)) LyricsFadeStyle = LyricsFadeStyle.Sequential;

        // A hand-edited or missing style block must not stop the widget starting.
        LyricsStyle = (LyricsStyle ?? new LyricsAppearance()).Normalize();
    }

    // ---- Version 1 -------------------------------------------------------

    /*
        Written by builds before the lyric style became one object, read once and then
        cleared. Nullable so that "absent" is distinguishable from "set to the default"
        — and so that they disappear from the file the moment the migration has run,
        rather than lingering as dead keys that look like live settings.
    */

    [JsonInclude]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LyricsAppearance? PanelAppearance { get; set; }

    [JsonInclude]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LyricsAppearance? InlineAppearance { get; set; }

    [JsonInclude]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LyricsDisplayMode? LyricsDisplay { get; set; }

    [JsonInclude]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LyricsPanelPosition? LyricsPosition { get; set; }

    [JsonInclude]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? LyricsCustomX { get; set; }

    [JsonInclude]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? LyricsCustomY { get; set; }

    [JsonInclude]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LyricsPanelWidth { get; set; }

    [JsonInclude]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LyricsPanelHeight { get; set; }

    /// <summary>
    /// Folds a version 1 file into <see cref="LyricsStyle"/>.
    /// </summary>
    /// <remarks>
    /// The two appearances become one, so the one for the mode that was not in use is
    /// dropped. That is the point of the change rather than a casualty of it: keeping
    /// both is what made a preset mean two different things depending on where the
    /// lyrics happened to be.
    /// </remarks>
    private void MigrateLyricsStyle()
    {
        if (PanelAppearance is null && InlineAppearance is null) return;

        var style = (LyricsDisplay == LyricsDisplayMode.Panel ? PanelAppearance : InlineAppearance)
            ?? new LyricsAppearance();

        style.Display = LyricsDisplay ?? LyricsDisplayMode.Inline;
        style.Position = LyricsPosition ?? style.Position;
        style.CustomX = LyricsCustomX ?? style.CustomX;
        style.CustomY = LyricsCustomY ?? style.CustomY;
        style.PanelWidth = LyricsPanelWidth ?? style.PanelWidth;
        style.PanelHeight = LyricsPanelHeight ?? style.PanelHeight;
        style.Schema = LyricsAppearance.CurrentSchema;

        LyricsStyle = style;

        PanelAppearance = null;
        InlineAppearance = null;
        LyricsDisplay = null;
        LyricsPosition = null;
        LyricsCustomX = null;
        LyricsCustomY = null;
        LyricsPanelWidth = null;
        LyricsPanelHeight = null;

        Version = CurrentVersion;
    }
}
