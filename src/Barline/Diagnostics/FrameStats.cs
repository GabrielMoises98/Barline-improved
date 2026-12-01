using System.Diagnostics;
using System.Windows.Media;

namespace Barline.Diagnostics;

/// <summary>
/// Logs how smoothly frames are arriving, every few seconds, when the debug log is on.
/// </summary>
/// <remarks>
/// Measured from <see cref="CompositionTarget.Rendering"/>, which fires once per frame
/// WPF composes. Gaps much longer than the display's frame time are dropped frames: the
/// UI thread or the compositor could not keep up.
/// </remarks>
internal static class FrameStats
{
    private static readonly List<double> Gaps = new(512);
    private static TimeSpan _last;
    private static readonly Stopwatch Window = new();

    public static void Start()
    {
        if (!DebugLog.IsEnabled) return;

        int tier = RenderCapability.Tier >> 16;
        DebugLog.Write($"frames: render tier {tier} (2 = full GPU, 0 = software)");

        Window.Start();
        CompositionTarget.Rendering += OnRendering;
    }

    private static void OnRendering(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs args || args.RenderingTime == _last) return;

        if (_last != TimeSpan.Zero)
        {
            double gap = (args.RenderingTime - _last).TotalMilliseconds;
            Gaps.Add(gap);

            // Each stall on its own line, timestamped, so it can be matched to whatever
            // the log says happened just before it.
            if (gap > 50d) DebugLog.Write($"frames: STALL {gap:F0}ms");
        }

        _last = args.RenderingTime;

        if (Window.Elapsed.TotalSeconds < 3d || Gaps.Count == 0) return;

        Gaps.Sort();
        double avg = Gaps.Average();
        double p95 = Gaps[(int)(Gaps.Count * 0.95)];
        double max = Gaps[^1];
        int slow = Gaps.Count(g => g > 34d);
        double fps = Gaps.Count / Window.Elapsed.TotalSeconds;

        DebugLog.Write(
            $"frames: {fps:F0} fps  avg {avg:F1}ms  p95 {p95:F1}ms  max {max:F0}ms  dropped(>34ms) {slow}/{Gaps.Count}");

        Gaps.Clear();
        Window.Restart();
    }
}
