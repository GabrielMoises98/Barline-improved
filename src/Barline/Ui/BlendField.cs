using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Barline.Audio;

namespace Barline.Ui;

/// <summary>
/// The night sky and the beat effect mixed by the music: the sky always, with the beat
/// effect blended in over it as far as the music is heavy.
/// </summary>
/// <remarks>
/// <para>
/// Listens for the kick itself, so it can tell the tempo however much of each effect is
/// showing. <see cref="TempoMeter.Heaviness"/> turns the tempo and the run of hits into
/// how heavy the music is: it comes up over a few seconds of heavy kicks, and is held
/// for several seconds after, so a fill or a short breakdown does not take it away.
/// </para>
/// <para>
/// The mix is made by turning each effect's own brightness, reactivity and flash up and
/// down rather than its opacity, so both still draw straight to the window with no
/// layer in between: calm music shows the sky with only a whisper of the beat effect;
/// heavy music brings the beat effect up full and dims the sky a little behind it. The
/// beat effect is stopped altogether while there is none of it to show.
/// </para>
/// </remarks>
internal sealed class BlendField : Grid, ITaskbarEffect
{
    /// <summary>How far the sky dims with the beat effect fully in.</summary>
    private const double SkyDim = 0.45d;

    private readonly MusicEar _ear;
    private bool _running, _playing;
    private TimeSpan _lastFrame;
    private double _mix;

    // Each effect's own settings, which the mix scales down from.
    private double _skyBrightness, _beatBrightness, _beatReactivity, _beatFlash;

    public BlendField(Starfield stars, BeatField beat, MusicEar ear)
    {
        _ear = ear;
        IsHitTestVisible = false;
        Stars = stars;
        Beat = beat;

        Beat.Visibility = Visibility.Collapsed;
        Children.Add(Stars);
        Children.Add(Beat);
        Rebase();
    }

    /// <summary>
    /// Takes the effects' current brightness, reactivity and flash as their full
    /// settings, to mix down from. Called after the settings are put on them.
    /// </summary>
    public void Rebase()
    {
        _skyBrightness = Stars.Brightness;
        _beatBrightness = Beat.Brightness;
        _beatReactivity = Beat.Reactivity;
        _beatFlash = Beat.FlashStrength;
        Apply();
    }

    public Starfield Stars { get; }

    public BeatField Beat { get; }

    public bool IsPlaying
    {
        get => _playing;
        set
        {
            _playing = value;
            _ear.IsPlaying = value;
            Stars.IsPlaying = value;
            Beat.IsPlaying = value;
        }
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        _lastFrame = TimeSpan.Zero;
        Stars.Start();
        if (_mix > 0d) Beat.Start();
        CompositionTarget.Rendering += OnRendering;
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= OnRendering;
        Stars.Stop();
        Beat.Stop();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs args || args.RenderingTime == _lastFrame) return;

        _lastFrame = args.RenderingTime;
        _ear.Tick(args.RenderingTime);

        // A little heaviness shows a little of the beat effect; from about 0.6 it is all in.
        double mix = SmoothStep(0.08d, 0.6d, _ear.Heaviness);

        if (Math.Abs(mix - _mix) < 0.002d && (mix > 0d || _mix == 0d)) return;
        _mix = mix < 0.01d ? 0d : mix;
        Apply();
    }

    /// <summary>Puts the mix on the two effects, starting the beat effect when any of it shows.</summary>
    private void Apply()
    {
        Stars.Brightness = _skyBrightness * (1d - (SkyDim * _mix));
        Beat.Brightness = _beatBrightness * _mix;
        Beat.Reactivity = _beatReactivity * (0.4d + (0.6d * _mix));
        Beat.FlashStrength = _beatFlash * _mix * _mix;

        if (_mix > 0d)
        {
            Beat.Visibility = Visibility.Visible;
            if (_running) Beat.Start();
        }
        else
        {
            Beat.Stop();
            Beat.Visibility = Visibility.Collapsed;
        }
    }

    private static double SmoothStep(double from, double to, double x)
    {
        double t = Math.Clamp((x - from) / (to - from), 0d, 1d);
        return t * t * (3d - (2d * t));
    }
}
