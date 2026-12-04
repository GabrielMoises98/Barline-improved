using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Barline.Audio;
using Barline.Lyrics;
using Barline.Media;
using Barline.Settings;
using Barline.Ui;
using static Barline.Shell.NativeMethods;

namespace Barline.Shell;

/// <summary>
/// A transparent window laid over one taskbar that draws the taskbar effect chosen in
/// settings: the night sky, the beat effect, the two blended, or the deep sea. There is
/// one for every monitor's taskbar; see <see cref="SkyManager"/>.
/// </summary>
/// <remarks>
/// <para>
/// It cannot go under the taskbar's icons, because the taskbar is one window of
/// Explorer's, so it goes over them and lets every click straight through
/// (<c>WS_EX_TRANSPARENT</c>). Nothing but light is drawn, so the icons still read
/// through it.
/// </para>
/// <para>
/// Owned by its taskbar, so it rides above it when the taskbar raises itself. On the
/// taskbar the widget is on, it is kept directly under the widget, so the widget is
/// always in front of the sky.
/// </para>
/// </remarks>
internal sealed class StarfieldWindow : Window
{
    private readonly IntPtr _taskbar;
    private readonly SettingsStore _settings;
    private readonly OverlayWindow _widget;
    private readonly TaskbarTracker _tracker;
    private readonly MediaSessionService _media;
    private readonly LoopbackAnalyzer _analyzer;
    private readonly Starfield _field = new();
    private readonly DispatcherTimer _follow;

    /// <summary>Each made the first time it is chosen, and kept after.</summary>
    private BeatField? _beat;
    private BlendField? _blend;
    private OceanField? _ocean;

    /// <summary>The blend's two backdrops, each made the first time it is chosen.</summary>
    private Starfield? _blendSky;
    private OceanField? _blendOcean;

    /// <summary>What listens for how heavy the music is, shared by every taskbar's automatic effect.</summary>
    private static MusicEar? s_ear;

    /// <summary>Whichever effect is showing: the window's content.</summary>
    private ITaskbarEffect _effect;

    private IntPtr _hwnd;
    private bool _shown;
    private RECT _placed;

    public StarfieldWindow(
        IntPtr taskbar,
        TaskbarTracker tracker,
        MediaSessionService media,
        LoopbackAnalyzer analyzer,
        SettingsStore settings,
        OverlayWindow widget)
    {
        _taskbar = taskbar;
        _tracker = tracker;
        _media = media;
        _analyzer = analyzer;
        _settings = settings;
        _widget = widget;
        _effect = _field;

        Title = "Barline sky";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = false;
        IsHitTestVisible = false;
        Focusable = false;
        Width = 10;
        Height = 10;
        Left = -10000;
        Top = -10000;
        Content = _field;

        _field.LevelSource = levels => analyzer.TryGetLevels(levels);
        _field.BandCount = () => analyzer.BandCount;
        _field.TintSource = () => AlbumColor.ForEffects;
        _field.IsPlaying = media.Current?.IsPlaying == true;

        media.TrackChanged += OnTrackChanged;
        tracker.Changed += OnTaskbarChanged;
        settings.Changed += OnSettingsChanged;

        // Follows its own taskbar: where it is, whether it is showing, and whether a
        // fullscreen app has covered its monitor. Also what puts the sky back after
        // Show Desktop, and back under the widget after the widget re-asserts itself.
        _follow = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        _follow.Tick += (_, _) => Refresh(reassert: true);
        _follow.Start();

        ApplySettings();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;

        // Click-through, never activated, never in Alt+Tab.
        var ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        ex |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex));
        SetWindowLongPtr(_hwnd, GWLP_HWNDPARENT, _taskbar);

        Refresh(reassert: false);
    }

    /// <summary>Stops listening and closes, once its taskbar has gone.</summary>
    public void Retire()
    {
        _follow.Stop();
        _effect.Stop();
        _media.TrackChanged -= OnTrackChanged;
        _tracker.Changed -= OnTaskbarChanged;
        _settings.Changed -= OnSettingsChanged;
        Close();
    }

    private void OnTrackChanged(object? sender, TrackInfo? track)
    {
        if (track is not null) s_ear?.Song($"{track.SourceAppId}|{track.Artist}|{track.Title}");
        _effect.IsPlaying = track?.IsPlaying == true;
    }

    private void OnTaskbarChanged(object? sender, TaskbarState state) => Refresh(reassert: false);

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        ApplySettings();
        Refresh(reassert: false);
    }

    private void ApplySettings()
    {
        var s = _settings.Current;

        ConfigureStars(_field, s);

        if (s.SkyStyle == SkyStyle.Beat)
        {
            UseEffect(ConfigureBeat(_beat ??= CreateBeatField(), s));
        }
        else if (s.SkyStyle == SkyStyle.Ocean)
        {
            // A sea of its own, as the night sky has: an element shows in one place at a
            // time, and the blend's is a child of the blend.
            UseEffect(ConfigureOcean(_ocean ??= CreateOcean(), s));
        }
        else if (s.SkyStyle == SkyStyle.Blend)
        {
            IBackdropEffect backdrop = s.BlendBackdrop == BlendBackdrop.Ocean
                ? ConfigureOcean(_blendOcean ??= CreateOcean(), s)
                : ConfigureStars(_blendSky ??= CreateSky(), s);

            var blend = _blend ??= CreateBlend(backdrop);
            blend.UseBackdrop(backdrop);
            ConfigureBeat(blend.Beat, s);
            if (s_ear is not null) s_ear.Sensitivity = s.BeatSensitivity / 100d;
            blend.Rebase();
            UseEffect(blend);
        }
        else
        {
            UseEffect(_field);
        }
    }

    private static BeatField ConfigureBeat(BeatField beat, WidgetSettings s)
    {
        beat.Reactivity = s.StarReactivity / 100d;
        beat.Brightness = s.StarBrightness / 100d;
        beat.Tint = s.StarArtTint;
        beat.FlashStrength = s.BeatFlash / 100d;
        beat.Sensitivity = s.BeatSensitivity / 100d;
        beat.ShowShockwaves = s.BeatShockwaves;
        beat.SparkAmount = s.BeatSparks / 100d;
        beat.ShowStreaks = s.BeatStreaks;
        beat.ShowSpectrum = s.BeatSpectrum;
        return beat;
    }

    private BlendField CreateBlend(IBackdropEffect backdrop)
    {
        // One ear for every taskbar, so all of them mix alike.
        var ear = s_ear ??= new MusicEar
        {
            LevelSource = levels => _analyzer.TryGetLevels(levels),
            DecibelSource = decibels => _analyzer.TryGetDecibels(decibels),
            BandCount = () => _analyzer.BandCount,
        };

        return new BlendField(backdrop, CreateBeatField(), ear);
    }

    private Starfield CreateSky() => new()
    {
        LevelSource = levels => _analyzer.TryGetLevels(levels),
        BandCount = () => _analyzer.BandCount,
        TintSource = () => AlbumColor.ForEffects,
    };

    private OceanField CreateOcean() => new()
    {
        LevelSource = levels => _analyzer.TryGetLevels(levels),
        BandCount = () => _analyzer.BandCount,
        TintSource = () => AlbumColor.ForEffects,
    };

    private static OceanField ConfigureOcean(OceanField ocean, WidgetSettings s)
    {
        ocean.Reactivity = s.StarReactivity / 100d;
        ocean.Brightness = s.StarBrightness / 100d;
        ocean.Tint = s.StarArtTint;
        ocean.Density = s.OceanPlankton;
        ocean.JellyCount = s.OceanJellyfish;
        ocean.KelpCount = s.OceanKelp;
        ocean.BubbleAmount = s.OceanBubbles / 100d;
        ocean.ShaftCount = s.OceanLightShafts;
        ocean.ShoalRate = s.OceanShoalRate;
        ocean.MantaRate = s.OceanMantaRate;
        return ocean;
    }

    private static Starfield ConfigureStars(Starfield field, WidgetSettings s)
    {
        field.Density = s.StarDensity;
        field.Reactivity = s.StarReactivity / 100d;
        field.Brightness = s.StarBrightness / 100d;
        field.ShowConstellations = s.StarConstellations;
        field.ShowMeteors = s.StarShootingStars;
        field.ShowNebula = s.StarNebula;
        field.Tint = s.StarArtTint;
        field.ShowSpace = s.StarSpaceObjects;
        field.GalaxyCount = s.StarGalaxies;
        field.BlackHoleCount = s.StarBlackHoles;
        field.PulsarCount = s.StarPulsars;
        field.AsteroidCount = s.StarAsteroids;
        field.SupernovaRate = s.StarSupernovaRate;
        field.CometRate = s.StarCometRate;
        field.SatelliteRate = s.StarSatelliteRate;
        field.UfoRate = s.StarUfoRate;
        return field;
    }

    private BeatField CreateBeatField() => new()
    {
        LevelSource = levels => _analyzer.TryGetLevels(levels),
        BandCount = () => _analyzer.BandCount,
        // A cover with no color is drawn in white or silver by its gray; only with no
        // cover at all is there nothing to follow.
        TintSource = () => AlbumColor.ForEffects,

        // Bursts from the middle of the taskbar, not the widget, which on the main
        // taskbar sits wherever the lyrics are.
    };

    /// <summary>Swaps the effect on show, carrying over whether it is running and whether music is playing.</summary>
    private void UseEffect(ITaskbarEffect effect)
    {
        if (ReferenceEquals(effect, _effect)) return;

        _effect.Stop();
        _effect = effect;
        effect.IsPlaying = _media.Current?.IsPlaying == true;
        Content = effect;
        if (_shown) effect.Start();
    }

    /// <summary>
    /// The window to sit directly under: the widget, when this is the taskbar it is on;
    /// otherwise just the top of the topmost band.
    /// </summary>
    private IntPtr InsertAfter =>
        _taskbar == _tracker.TaskbarHandle && _widget.WidgetHandle != IntPtr.Zero
            ? _widget.WidgetHandle
            : HWND_TOPMOST;

    private void Refresh(bool reassert)
    {
        if (_hwnd == IntPtr.Zero) return;

        RECT rect = default;
        bool show =
            _settings.Current.StarfieldEnabled &&
            IsWindow(_taskbar) &&
            IsWindowVisible(_taskbar) &&
            GetWindowRect(_taskbar, out rect) &&
            !FullscreenOnMyMonitor();

        if (!show)
        {
            HideSky();
            return;
        }

        if (!_shown || !rect.Equals(_placed))
        {
            SetWindowPos(_hwnd, InsertAfter, rect.Left, rect.Top, rect.Width, rect.Height,
                SWP_NOACTIVATE | SWP_SHOWWINDOW);
            _placed = rect;
            _shown = true;
            _effect.Start();
        }
        else if (reassert)
        {
            SetWindowPos(_hwnd, InsertAfter, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
    }

    private void HideSky()
    {
        _effect.Stop();
        if (!_shown) return;
        _shown = false;

        SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_HIDEWINDOW);
    }

    /// <summary>
    /// True when the foreground window covers the whole of this taskbar's monitor. A
    /// game or video fullscreen on one screen hides only that screen's sky.
    /// </summary>
    private bool FullscreenOnMyMonitor()
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == _taskbar || fg == _hwnd) return false;

        var cls = GetWindowClass(fg);
        if (cls is "Progman" or "WorkerW" or TaskbarClass or SecondaryTaskbarClass) return false;

        var mine = MonitorFromWindow(_taskbar, MONITOR_DEFAULTTONEAREST);
        if (mine == IntPtr.Zero || MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST) != mine) return false;

        if (!GetWindowRect(fg, out var wr)) return false;

        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(mine, ref mi)) return false;

        var m = mi.rcMonitor;
        return wr.Left <= m.Left && wr.Top <= m.Top && wr.Right >= m.Right && wr.Bottom >= m.Bottom;
    }
}

/// <summary>
/// Keeps one night-sky window on every monitor's taskbar, adding one when a monitor
/// is plugged in and closing it when its taskbar goes away.
/// </summary>
/// <remarks>
/// The widget itself stays on the monitor chosen in settings; only the sky spreads.
/// </remarks>
internal sealed class SkyManager
{
    private readonly Func<IntPtr, StarfieldWindow> _create;
    private readonly Dictionary<IntPtr, StarfieldWindow> _skies = [];
    private readonly DispatcherTimer _scan;

    public SkyManager(Func<IntPtr, StarfieldWindow> create)
    {
        _create = create;

        // Taskbars come and go with monitors and Explorer restarts. Listing them is a
        // handful of FindWindow calls, so a slow poll is the simplest way to keep up.
        _scan = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2),
        };
        _scan.Tick += (_, _) => Sync();
    }

    public void Start()
    {
        Sync();
        _scan.Start();
    }

    private void Sync()
    {
        var current = Displays.TaskbarHandles().Where(h => h != IntPtr.Zero).ToHashSet();

        foreach (var gone in _skies.Keys.Where(h => !current.Contains(h)).ToList())
        {
            _skies[gone].Retire();
            _skies.Remove(gone);
        }

        foreach (var taskbar in current)
        {
            if (_skies.ContainsKey(taskbar)) continue;

            var sky = _create(taskbar);
            sky.Show();
            _skies[taskbar] = sky;
        }
    }
}
