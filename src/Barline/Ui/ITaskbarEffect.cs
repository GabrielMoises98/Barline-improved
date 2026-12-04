namespace Barline.Ui;

/// <summary>
/// Something drawn across a whole taskbar by the sky window: the night sky, or the beat
/// effect. One is shown at a time, picked in settings.
/// </summary>
internal interface ITaskbarEffect
{
    /// <summary>Whether music is playing, so the effect can rest while it is not.</summary>
    bool IsPlaying { get; set; }

    /// <summary>Starts drawing every frame. Called when its window is shown.</summary>
    void Start();

    /// <summary>Stops drawing. Called when its window is hidden or the effect is swapped out.</summary>
    void Stop();
}

/// <summary>
/// An effect <see cref="BlendField"/> can mix the beat effect over: the night sky or the
/// deep sea. Shown on its own, it is a taskbar effect like any other.
/// </summary>
internal interface IBackdropEffect : ITaskbarEffect
{
    /// <summary>Overall brightness, 0..1. The blend turns it down as the beat effect comes in.</summary>
    double Brightness { get; set; }
}
