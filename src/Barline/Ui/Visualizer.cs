using System.Windows;
using System.Windows.Media;
using Barline.Settings;

namespace Barline.Ui;

/// <summary>
/// The Apple-Music-style bar visualizer: a small row of rounded bars that respond
/// to what is playing.
/// </summary>
/// <remarks>
/// <para>
/// The element owns only presentation — smoothing, resting behavior and drawing.
/// Its input is either an external spectrum (see <see cref="SetLevels"/>, driven by
/// the FFT) or a built-in decorative motion used when no audio source is available.
/// Keeping the two interchangeable means the render path is identical either way.
/// </para>
/// <para>
/// Bars never flatline and never thrash: levels are clamped to
/// <see cref="MinFraction"/>..1 and smoothed with a fast attack and slow decay, so
/// quiet passages still read as alive and loud ones stay legible rather than
/// strobing.
/// </para>
/// </remarks>
internal sealed class Visualizer : FrameworkElement
{
    /// <summary>Bar count when nothing says otherwise — the shipped design.</summary>
    public const int DefaultBarCount = 4;

    /// <summary>Bar width and spacing when nothing says otherwise: the shipped 3px and 3px.</summary>
    public const double DefaultBarWidth = 3d;
    public const double DefaultBarGap = 3d;

    /// <summary>Full height of a bar unless the settings say otherwise.</summary>
    public const double DefaultMaxBarHeight = 18d;

    // Time constants, in seconds. Attack is quick enough to catch transients;
    // decay is slow enough that the motion reads as fluid rather than twitchy.
    private const double AttackTau = 0.035d;
    private const double DecayTau = 0.220d;

    private int _barCount = DefaultBarCount;
    private double[] _current = new double[DefaultBarCount];
    private double[] _target = new double[DefaultBarCount];

    // Peak caps: where each bar's marker sits, and how long it has left to hold
    // there before it starts to fall.
    private double[] _peak = new double[DefaultBarCount];
    private double[] _peakHold = new double[DefaultBarCount];
    private double[] _peakSpeed = new double[DefaultBarCount];

    /// <summary>How long a peak marker waits at the top before it falls.</summary>
    private const double PeakHoldSeconds = 0.35d;

    /// <summary>How fast a falling marker speeds up, in bar heights per second squared.</summary>
    private const double PeakGravity = 2.2d;

    /// <summary>Thickness of a peak marker, and its distance from the bar it caps.</summary>
    private const double PeakThickness = 2d;
    private const double PeakGap = 2d;

    // Deliberately irrational-ish ratios so the decorative loop never lines up
    // into an obvious repeating pattern. The first four are the shipped values, so
    // the default count animates exactly as it always has.
    private static readonly double[] DecorativeRates =
        [2.9d, 3.7d, 2.3d, 3.1d, 3.5d, 2.6d, 3.3d, 2.8d];
    private static readonly double[] DecorativePhases =
        [0.0d, 1.7d, 3.4d, 5.1d, 0.9d, 2.6d, 4.3d, 6.0d];

    private TimeSpan _lastFrame;
    private double _elapsed;
    private bool _subscribed;

    public Visualizer()
    {
        // Constant regardless of count: the bars divide a fixed budget rather than
        // extending past it, so the reserved zone never has to reflow.
        Width = RowWidth(DefaultBarCount, DefaultBarWidth, DefaultBarGap);   // 21px
        Height = DefaultMaxBarHeight;
        IsHitTestVisible = false;

        Loaded += (_, _) => UpdateSubscription();
        Unloaded += (_, _) => Unsubscribe();

        // The widget is hidden whenever a fullscreen app is foreground or nothing
        // is playing. Without this the frame loop would keep animating bars that
        // nobody can see.
        IsVisibleChanged += (_, _) => UpdateSubscription();
    }

    // ---- Public surface ---------------------------------------------------

    public static readonly DependencyProperty BarBrushProperty =
        DependencyProperty.Register(
            nameof(BarBrush), typeof(Brush), typeof(Visualizer),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush BarBrush
    {
        get => (Brush)GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    /// <summary>
    /// How many bars are drawn. Each is <see cref="BarWidth"/> wide with
    /// <see cref="BarGap"/> between them, so more bars make a longer row.
    /// </summary>
    /// <remarks>
    /// Levels already in flight are kept where they overlap, so changing the count
    /// while playing grows or trims the row rather than dropping every bar to rest
    /// and climbing back up.
    /// </remarks>
    public int BarCount
    {
        get => _barCount;
        set
        {
            value = Math.Max(1, value);
            if (_barCount == value) return;

            _barCount = value;
            _current = Resize(_current, value);
            _target = Resize(_target, value);
            _peak = Resize(_peak, value);
            _peakHold = Resize(_peakHold, value);
            _peakSpeed = Resize(_peakSpeed, value);

            Width = RowWidth(value, _barWidth, _barGap);
            InvalidateVisual();
        }
    }

    private double _barWidth = DefaultBarWidth;
    private double _barGap = DefaultBarGap;

    /// <summary>Width of each bar, in logical pixels.</summary>
    public double BarWidth
    {
        get => _barWidth;
        set
        {
            value = Math.Clamp(value, 0.5d, 64d);
            if (Math.Abs(_barWidth - value) < 0.001d) return;

            _barWidth = value;
            Width = RowWidth(_barCount, _barWidth, _barGap);
            InvalidateVisual();
        }
    }

    /// <summary>Space between neighboring bars, in logical pixels.</summary>
    public double BarGap
    {
        get => _barGap;
        set
        {
            value = Math.Clamp(value, 0d, 64d);
            if (Math.Abs(_barGap - value) < 0.001d) return;

            _barGap = value;
            Width = RowWidth(_barCount, _barWidth, _barGap);
            InvalidateVisual();
        }
    }

    private double _cornerRoundness = 1d;

    /// <summary>
    /// How rounded the bar ends are, 0..1: 0 is square, 1 is fully rounded.
    /// </summary>
    public double CornerRoundness
    {
        get => _cornerRoundness;
        set
        {
            value = Math.Clamp(value, 0d, 1d);
            if (Math.Abs(_cornerRoundness - value) < 0.001d) return;
            _cornerRoundness = value;
            InvalidateVisual();
        }
    }

    /// <summary>
    /// Draws the marker above a bar's recent peak, on whichever end of the bar moves.
    /// Hidden while it sits on the bar, so a bar at rest is not doubled.
    /// </summary>
    private void DrawPeak(DrawingContext dc, Brush brush, int i, double x, double barWidth, double rest)
    {
        // Room for the marker comes out of the bar's travel, so a bar at full height
        // and its cap still fit in the element.
        double reach = _maxBarHeight - PeakGap - PeakThickness;
        if (reach <= rest) return;

        double peakHeight = rest + _peak[i] * (reach - rest);
        double barHeight = rest + _current[i] * (_maxBarHeight - rest);
        if (peakHeight + PeakGap <= barHeight + 0.5d) return;

        double thickness = PeakThickness;
        double radius = Math.Min(thickness / 2d, barWidth / 2d * _cornerRoundness);
        double centerY = ActualHeight / 2d;

        void Cap(double top) =>
            dc.DrawRoundedRectangle(brush, null, new Rect(x, top, barWidth, thickness), radius, radius);

        switch (_growth)
        {
            case VisualizerGrowth.Up:
                Cap(ActualHeight - peakHeight - PeakGap - thickness);
                break;
            case VisualizerGrowth.Down:
                Cap(peakHeight + PeakGap);
                break;
            default:
                Cap(centerY - peakHeight / 2d - PeakGap - thickness);
                Cap(centerY + peakHeight / 2d + PeakGap);
                break;
        }
    }

    /// <summary>
    /// Draws one bar. Growing from the middle, both ends are rounded. Growing up or down,
    /// the end it grows from is left square, so a bar sitting on an edge meets it flush
    /// instead of looking clipped.
    /// </summary>
    private void DrawBar(DrawingContext dc, Brush brush, Rect rect, double radius)
    {
        if (radius <= 0.01d)
        {
            dc.DrawRectangle(brush, null, rect);
            return;
        }

        if (_growth == VisualizerGrowth.Center)
        {
            dc.DrawRoundedRectangle(brush, null, rect, radius, radius);
            return;
        }

        bool roundTop = _growth == VisualizerGrowth.Up;
        var geometry = new StreamGeometry();
        var size = new Size(radius, radius);

        using (var g = geometry.Open())
        {
            if (roundTop)
            {
                g.BeginFigure(rect.BottomLeft, isFilled: true, isClosed: true);
                g.LineTo(new Point(rect.Left, rect.Top + radius), true, false);
                g.ArcTo(new Point(rect.Left + radius, rect.Top), size, 0, false, SweepDirection.Clockwise, true, false);
                g.LineTo(new Point(rect.Right - radius, rect.Top), true, false);
                g.ArcTo(new Point(rect.Right, rect.Top + radius), size, 0, false, SweepDirection.Clockwise, true, false);
                g.LineTo(rect.BottomRight, true, false);
            }
            else
            {
                g.BeginFigure(rect.TopLeft, isFilled: true, isClosed: true);
                g.LineTo(rect.TopRight, true, false);
                g.LineTo(new Point(rect.Right, rect.Bottom - radius), true, false);
                g.ArcTo(new Point(rect.Right - radius, rect.Bottom), size, 0, false, SweepDirection.Clockwise, true, false);
                g.LineTo(new Point(rect.Left + radius, rect.Bottom), true, false);
                g.ArcTo(new Point(rect.Left, rect.Bottom - radius), size, 0, false, SweepDirection.Clockwise, true, false);
            }
        }

        geometry.Freeze();
        dc.DrawGeometry(brush, null, geometry);
    }

    private bool _showPeaks;

    /// <summary>
    /// Whether each bar has a small marker at its recent peak, which holds for a moment
    /// and then falls back under gravity, the way hardware spectrum meters do.
    /// </summary>
    public bool ShowPeaks
    {
        get => _showPeaks;
        set
        {
            if (_showPeaks == value) return;
            _showPeaks = value;
            InvalidateVisual();
        }
    }

    private VisualizerGrowth _growth = VisualizerGrowth.Center;

    /// <summary>Which way the bars grow: out from the middle, up from the bottom, or down from the top.</summary>
    public VisualizerGrowth Growth
    {
        get => _growth;
        set
        {
            if (_growth == value) return;
            _growth = value;
            InvalidateVisual();
        }
    }

    private double _maxBarHeight = DefaultMaxBarHeight;

    /// <summary>How tall a bar gets at full level, in logical pixels.</summary>
    public double MaxBarHeight
    {
        get => _maxBarHeight;
        set
        {
            value = Math.Clamp(value, 4d, 64d);
            if (Math.Abs(_maxBarHeight - value) < 0.001d) return;

            _maxBarHeight = value;
            Height = value;
            InvalidateVisual();
        }
    }

    /// <summary>
    /// Width of a row: every bar at its width, with a gap between each neighbor.
    /// </summary>
    /// <remarks>
    /// The whole of the sizing rule. Nothing is fitted to a box or spread across a
    /// space: the row is exactly as long as its bars and gaps make it, and the widget
    /// places it from there.
    /// </remarks>
    public static double RowWidth(int barCount, double barWidth, double barGap)
    {
        barCount = Math.Max(1, barCount);
        return (barCount * barWidth) + ((barCount - 1) * barGap);
    }

    private static double[] Resize(double[] source, int length)
    {
        var resized = new double[length];
        source.AsSpan(0, Math.Min(source.Length, length)).CopyTo(resized);
        return resized;
    }

    private bool _isActive;

    /// <summary>
    /// True while media is playing. When false the bars ease down to rest and the
    /// per-frame callback detaches, so a paused widget costs nothing.
    /// </summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            UpdateSubscription();
        }
    }

    /// <summary>
    /// Optional source of real spectrum data. It fills the supplied array with
    /// levels in 0..1 and returns true when it has data.
    /// </summary>
    /// <remarks>
    /// When this is absent or returns false the decorative motion takes over, so
    /// the fallback is automatic if audio capture is unavailable or drops out
    /// mid-track. Nothing else needs to know which source is driving the bars.
    /// </remarks>
    public Func<double[], bool>? LevelSource { get; set; }

    // ---- Frame loop -------------------------------------------------------

    /// <summary>
    /// Starts the frame loop. It runs while active to animate, and while inactive
    /// to ease the bars down — <see cref="OnRendering"/> detaches itself once an
    /// inactive visualizer has settled, or as soon as it stops being visible.
    /// </summary>
    private void UpdateSubscription()
    {
        if (IsVisible) Subscribe();
    }

    private void Subscribe()
    {
        if (_subscribed) return;
        _subscribed = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
    }

    private void Unsubscribe()
    {
        if (!_subscribed) return;
        _subscribed = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs args) return;

        // Nothing to animate while off-screen; re-armed by IsVisibleChanged.
        if (!IsVisible)
        {
            Unsubscribe();
            return;
        }

        // WPF can raise Rendering more than once for the same frame.
        if (args.RenderingTime == _lastFrame) return;

        double dt = _lastFrame == TimeSpan.Zero
            ? 1d / 60d
            : (args.RenderingTime - _lastFrame).TotalSeconds;
        _lastFrame = args.RenderingTime;

        // Guard against pathological deltas after the app is suspended.
        dt = Math.Clamp(dt, 1d / 240d, 0.25d);
        _elapsed += dt;

        if (!IsActive)
        {
            Array.Fill(_target, 0d);
        }
        else if (LevelSource is not null && LevelSource(_target))
        {
            for (int i = 0; i < BarCount; i++)
                _target[i] = Math.Clamp(_target[i], 0d, 1d);
        }
        else
        {
            UpdateDecorativeTargets();
        }

        bool settled = Advance(dt);
        InvalidateVisual();

        // Once paused and fully at rest there is nothing left to animate.
        if (!IsActive && settled)
            Unsubscribe();
    }

    private void UpdateDecorativeTargets()
    {
        for (int i = 0; i < BarCount; i++)
        {
            // Past the table, cycle it with an offset so repeated bars do not move in step.
            int slot = i % DecorativeRates.Length;
            double extra = (i / DecorativeRates.Length) * 0.37d;
            double wave = Math.Sin(_elapsed * (DecorativeRates[slot] + extra) + DecorativePhases[slot] + extra * 5d);
            // Bias upward so bars spend more time in the expressive upper range.
            _target[i] = 0.55d + 0.45d * wave;
        }
    }

    /// <summary>Eases current levels toward their targets. Returns true once at rest.</summary>
    private bool Advance(double dt)
    {
        // Exponential smoothing expressed per-second, so motion is identical
        // regardless of display refresh rate.
        double attack = 1d - Math.Exp(-dt / AttackTau);
        double decay = 1d - Math.Exp(-dt / DecayTau);

        bool settled = true;
        for (int i = 0; i < BarCount; i++)
        {
            double target = _target[i];
            double rate = target > _current[i] ? attack : decay;
            _current[i] += (target - _current[i]) * rate;

            if (Math.Abs(_current[i] - target) > 0.002d)
                settled = false;

            // The marker is pushed up by the bar, waits, then falls faster and faster
            // until it lands back on the bar.
            if (_current[i] >= _peak[i])
            {
                _peak[i] = _current[i];
                _peakHold[i] = PeakHoldSeconds;
                _peakSpeed[i] = 0d;
            }
            else if (_peakHold[i] > 0d)
            {
                _peakHold[i] -= dt;
            }
            else
            {
                _peakSpeed[i] += PeakGravity * dt;
                _peak[i] = Math.Max(_current[i], _peak[i] - _peakSpeed[i] * dt);
            }

            if (_showPeaks && _peak[i] - _current[i] > 0.002d)
                settled = false;
        }
        return settled;
    }

    // ---- Drawing ----------------------------------------------------------

    protected override void OnRender(DrawingContext dc)
    {
        var brush = BarBrush;
        if (brush is null) return;

        double barWidth = _barWidth;
        double barGap = _barGap;

        // Hand-edited or not, the arrays must cover the count being drawn.
        if (_current.Length < _barCount) return;

        double centerY = ActualHeight / 2d;
        // The style's share of a fully rounded cap: 1 is a pill, 0 a sharp rectangle.
        double radius = barWidth / 2d * _cornerRoundness;

        double startX = 0d;

        // At rest a bar is a 2px sliver whatever its width, and from there it uses the
        // whole height, as FluentFlyout's bars do. Tying the rest to the width made wide
        // bars sit half-grown: 13px bars rested 13px tall and had 9px left to move. A
        // short bar just rounds less, since DrawBar clamps its radius to half its height.
        double rest = Math.Min(_maxBarHeight, 2d);

        for (int i = 0; i < _barCount; i++)
        {
            double height = rest + _current[i] * (_maxBarHeight - rest);
            double x = startX + (i * (barWidth + barGap));

            double top = Growth switch
            {
                VisualizerGrowth.Up => ActualHeight - height,
                VisualizerGrowth.Down => 0d,
                _ => centerY - (height / 2d),
            };

            DrawBar(dc, brush, new Rect(x, top, barWidth, height), Math.Min(radius, height / 2d));

            if (_showPeaks) DrawPeak(dc, brush, i, x, barWidth, rest);
        }
    }
}
