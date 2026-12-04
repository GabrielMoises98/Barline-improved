// The band math in this file is adapted from FluentFlyout's taskbar visualizer
// (FluentFlyoutWPF/Classes/Visualizer.cs, ProcessFftData), Copyright (c) 2024-2026
// The FluentFlyout Authors, licensed GPL-3.0-or-later:
// https://github.com/unchihugo/FluentFlyout

using System.Diagnostics;
using NAudio.Dsp;
using Barline.Diagnostics;
using Barline.Settings;

namespace Barline.Audio;

/// <summary>
/// Turns a stream of mono samples into a small number of band levels for the
/// visualizer, using FluentFlyout's spectrum math.
/// </summary>
/// <remarks>
/// <para>
/// A 4096-point transform (about 85ms at 48kHz) with a Hamming window, split into
/// log-spaced bands from 40Hz to 8kHz. Each band takes the loudest bin in it rather
/// than the average, so a single strong note moves its bar fully. Higher bands are
/// boosted linearly (up to 76x at the top) to make up for music having far less
/// energy up there. Bars are then measured against the loudest band rather than a fixed
/// window, with a contrast curve, so a long row does not sit at one height.
/// </para>
/// <para>
/// The transform is recomputed on every block of samples over a sliding window,
/// rather than once per filled window as FluentFlyout does, so the bars update at
/// the capture rate. Smoothing is left to the visualizer.
/// </para>
/// </remarks>
internal sealed class SpectrumProcessor
{
    /// <summary>4096 samples: fine enough that even 24 bands each get bins of their own.</summary>
    internal const int FftSize = 4096;
    private const int FftOrder = 12;   // 2^12 == FftSize

    /// <summary>Span the bars cover, as in FluentFlyout.</summary>
    internal const double LowestHz = 40d;
    internal const double HighestHz = 8000d;

    /// <summary>
    /// The silence floor: anything quieter shows no bar. FluentFlyout's default
    /// sensitivity. Above it, levels are measured against the loudest band (see
    /// <see cref="MapLevels"/>) rather than a fixed ceiling.
    /// </summary>
    internal const double FloorDb = -50d;

    /// <summary>Gain added per band across the span: the top band gets 1 + 75.</summary>
    private const double HighBandBoost = 75d;

    private readonly float[] _buffer = new float[FftSize];
    private readonly float[] _window = new float[FftSize];
    private readonly Complex[] _fft = new Complex[FftSize];
    private readonly object _gate = new();

    private Band[] _plan;
    private double[] _bands;
    private double[] _decibels;
    private int _bandCount;

    internal readonly record struct Band(double LowHz, double HighHz, double Boost);

    // Tuning aid: band levels are only meaningful against real music, so the raw
    // dB and mapped level are sampled periodically when BARLINE_DEBUG is on.
    private readonly Stopwatch _logThrottle = Stopwatch.StartNew();

    // ---- Auto-level ----------------------------------------------------------

    /// <summary>
    /// How far below the loudest band a bar still shows, in dB. Narrower than the fixed
    /// 50dB window it replaces, which is what spreads the bars apart.
    /// </summary>
    internal const double LevelRangeDb = 30d;

    /// <summary>
    /// The lowest the reference may sink to. Stops a quiet passage, or the tail of a
    /// fade-out, being stretched until its noise fills every bar.
    /// </summary>
    internal const double MinReferenceDb = -32d;

    /// <summary>How fast the reference sinks after the loudest moment passes, in dB per second.</summary>
    private const double ReferenceFallDbPerSecond = 6d;

    /// <summary>
    /// The power each level is raised to after scaling. Above 1, so tall bars stay tall
    /// while the middle is pulled down, which is where neighbouring bars were landing.
    /// </summary>
    internal const double DefaultContrast = 1.6d;

    private double _contrast = DefaultContrast;

    /// <summary>The contrast power, from 1 (none) upward. Set from the settings.</summary>
    public double Contrast
    {
        get => Volatile.Read(ref _contrast);
        set => Volatile.Write(ref _contrast, Math.Clamp(value, 1d, 4d));
    }

    private double _referenceDb = MinReferenceDb;
    private readonly Stopwatch _referenceClock = Stopwatch.StartNew();

    /// <summary>
    /// Turns the bands' dB into bar levels against the loudest band, rather than a fixed
    /// window.
    /// </summary>
    /// <remarks>
    /// <para>
    /// With a fixed window and many bars, neighbouring bands carry nearly the same
    /// energy and the boosted upper ones crowd the top together, so the bars sat at
    /// roughly one height. Measured against the loudest band instead, the loudest is
    /// near full and the rest fall away from it in proportion, whatever the volume.
    /// </para>
    /// <para>
    /// The reference jumps up to a louder moment at once and sinks slowly after it, so
    /// a single hit does not flatten the bars around it and a quiet verse after a loud
    /// chorus is brought back up over a few seconds. Anything below FluentFlyout's
    /// -50dB floor is still silence and shows nothing.
    /// </para>
    /// </remarks>
    private void MapLevels()
    {
        double elapsed = _referenceClock.Elapsed.TotalSeconds;
        _referenceClock.Restart();
        elapsed = Math.Clamp(elapsed, 0d, 0.5d);

        double loudest = double.MinValue;
        for (int b = 0; b < _bandCount; b++)
            loudest = Math.Max(loudest, _decibels[b]);

        _referenceDb = Math.Max(
            Math.Max(loudest, _referenceDb - (ReferenceFallDbPerSecond * elapsed)),
            MinReferenceDb);

        double bottom = _referenceDb - LevelRangeDb;
        double contrast = Contrast;

        for (int b = 0; b < _bandCount; b++)
        {
            double db = _decibels[b];

            if (db <= FloorDb)
            {
                _bands[b] = 0d;
                continue;
            }

            double level = Math.Clamp((db - bottom) / LevelRangeDb, 0d, 1d);
            _bands[b] = Math.Pow(level, contrast);
        }
    }

    public SpectrumProcessor(int bandCount = WidgetSettings.DefaultBarCount)
    {
        for (int i = 0; i < FftSize; i++)
            _window[i] = (float)FastFourierTransform.HammingWindow(i, FftSize);

        _bandCount = Math.Max(1, bandCount);
        _plan = BuildPlan(_bandCount);
        _bands = new double[_bandCount];
        _decibels = new double[_bandCount];
    }

    /// <summary>
    /// How many bands the spectrum is split into. Follows the bar count, so the
    /// bars are always fed a band each.
    /// </summary>
    public int BandCount
    {
        get { lock (_gate) return _bandCount; }
        set
        {
            value = Math.Max(1, value);

            lock (_gate)
            {
                if (_bandCount == value) return;

                _bandCount = value;
                _plan = BuildPlan(value);
                _bands = new double[value];
                _decibels = new double[value];
            }
        }
    }

    /// <summary>
    /// Log-spaced bands from <see cref="LowestHz"/> to <see cref="HighestHz"/>, each
    /// with its share of the high-band boost.
    /// </summary>
    internal static Band[] BuildPlan(int bandCount)
    {
        bandCount = Math.Max(1, bandCount);
        var plan = new Band[bandCount];
        double ratio = HighestHz / LowestHz;

        for (int b = 0; b < bandCount; b++)
        {
            double lowHz = LowestHz * Math.Pow(ratio, (double)b / bandCount);
            double highHz = LowestHz * Math.Pow(ratio, (double)(b + 1) / bandCount);
            double boost = 1d + ((double)b / bandCount * HighBandBoost);

            plan[b] = new Band(lowHz, highHz, boost);
        }

        return plan;
    }

    /// <summary>
    /// The bins a band reads, as FluentFlyout picks them: from its low edge up to but
    /// not including its high edge, and always at least one.
    /// </summary>
    internal static (int Start, int End) BinsFor(Band band, int sampleRate)
    {
        double binHz = (double)sampleRate / FftSize;

        int start = (int)(band.LowHz / binHz);
        int end = (int)(band.HighHz / binHz);

        if (end <= start) end = start + 1;
        if (end >= FftSize / 2) end = (FftSize / 2) - 1;
        if (start >= end) start = end - 1;

        return (start, end);
    }

    /// <summary>Appends mono samples and recomputes the bands.</summary>
    public void Process(ReadOnlySpan<float> mono, int sampleRate)
    {
        if (mono.Length == 0 || sampleRate <= 0) return;

        int take = Math.Min(mono.Length, FftSize);

        // Slide the FIFO left and append the newest samples at the end.
        if (take < FftSize)
            Array.Copy(_buffer, take, _buffer, 0, FftSize - take);

        mono[^take..].CopyTo(_buffer.AsSpan(FftSize - take));

        Compute(sampleRate);
    }

    private double Amplitude(int bin)
    {
        double re = _fft[bin].X;
        double im = _fft[bin].Y;
        return Math.Sqrt((re * re) + (im * im));
    }

    private void Compute(int sampleRate)
    {
        for (int i = 0; i < FftSize; i++)
        {
            _fft[i].X = _buffer[i] * _window[i];
            _fft[i].Y = 0f;
        }

        FastFourierTransform.FFT(true, FftOrder, _fft);

        lock (_gate)
        {
            for (int b = 0; b < _bandCount; b++)
            {
                var band = _plan[b];
                var (start, end) = BinsFor(band, sampleRate);

                double peak = 0d;
                double binHz = (double)sampleRate / FftSize;

                if (band.HighHz - band.LowHz < binHz)
                {
                    // Narrower than a bin, which happens to the lowest bands at high bar
                    // counts. Neighbors would all read the same bin and move as one, so
                    // read the amplitude at the band's own center instead, between the
                    // two bins either side of it. Never bin 0, which is DC, not sound.
                    double position = Math.Clamp(Math.Sqrt(band.LowHz * band.HighHz) / binHz, 1d, (FftSize / 2) - 2d);
                    int below = (int)position;
                    double fraction = position - below;

                    peak = (Amplitude(below) * (1d - fraction)) + (Amplitude(below + 1) * fraction);
                }
                else
                {
                    // The loudest bin, not the average: one strong note fills its bar.
                    for (int i = start; i < end; i++)
                        peak = Math.Max(peak, Amplitude(i));
                }

                peak = Math.Max(peak * band.Boost, 0.001d);
                _decibels[b] = 20d * Math.Log10(peak);
            }

            MapLevels();

            if (_logThrottle.ElapsedMilliseconds >= 400)
            {
                _logThrottle.Restart();
                DebugLog.Write(
                    $"bands dB=[{string.Join(' ', _decibels.Select(d => d.ToString("F1").PadLeft(6)))}] " +
                    $"lvl=[{string.Join(' ', _bands.Select(l => l.ToString("F2")))}]");
            }
        }
    }

    /// <summary>Copies the most recent band levels. Safe to call from the render thread.</summary>
    public void CopyTo(Span<double> destination)
    {
        lock (_gate)
        {
            int n = Math.Min(destination.Length, _bandCount);
            for (int i = 0; i < n; i++)
                destination[i] = _bands[i];
        }
    }

    /// <summary>
    /// Copies the most recent band levels in decibels, before they are scaled against the
    /// loudest band. What the tempo is told from: scaled, a heavy kick that is itself the
    /// loudest band sits pinned at the top and barely moves.
    /// </summary>
    public void CopyDecibelsTo(Span<double> destination)
    {
        lock (_gate)
        {
            int n = Math.Min(destination.Length, _bandCount);
            for (int i = 0; i < n; i++)
                destination[i] = _decibels[i];
        }
    }

    /// <summary>The most recent band levels in decibels, before scaling. For tests.</summary>
    internal double[] Decibels()
    {
        lock (_gate) return (double[])_decibels.Clone();
    }

    public void Reset()
    {
        lock (_gate)
        {
            Array.Clear(_bands);
            Array.Clear(_buffer);
            _referenceDb = MinReferenceDb;
        }
    }
}
