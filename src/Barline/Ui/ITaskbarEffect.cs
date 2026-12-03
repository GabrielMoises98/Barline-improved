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
