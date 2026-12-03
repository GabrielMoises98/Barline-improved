using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Barline.Audio;
using Barline.Diagnostics;
using Barline.Lyrics;
using Barline.Media;
using Barline.Settings;
using Barline.Ui;
using static Barline.Shell.NativeMethods;

namespace Barline.Shell;

/// <summary>
/// The widget's host window: a transparent, non-activating overlay pinned to
/// whichever end of the taskbar Windows is not using. See
/// <see cref="TaskbarState.WidgetLeft"/>.
/// <para>
/// It paints no background of its own. The real taskbar's Mica / acrylic material
/// shows through, so the widget inherits the system backdrop exactly and stays
/// correct across theme, accent and transparency changes without us reproducing
/// any of it.
/// </para>
/// </summary>
internal partial class OverlayWindow : Window, IAlbumArtSource
{
    /// <summary>Widget width in logical (DPI-independent) pixels.</summary>
    internal const double WidgetLogicalWidth = 300d;

    /// <summary>Gap between the taskbar's left edge and the widget, in logical pixels.</summary>
    private const double LeftInsetLogical = 0d;

    // Layout constants, mirroring the XAML, used to derive the width available to
    // the title/artist lines. They must stay in sync with OverlayWindow.xaml:
    // Root Margin, the album-art width, the text block's left margin and the
    // right-zone width.
    private const double RootMarginLeft = 8d;
    private const double RootMarginRight = 12d;
    private const double ArtWidth = 32d;
    private const double TextMarginLeft = 10d;
    private const double RightZoneWidth = 88d;

    /// <summary>
    /// Logical width available to the title/artist text while the right zone is in
    /// use. Applied as an explicit width on the container: a NoWrap TextBlock in a star
    /// column otherwise expands to its full content width and is merely clipped, so its
    /// ActualWidth never reflects the visible width and the overflow fade cannot be
    /// placed.
    /// </summary>
    private const double AvailableTextWidth =
        WidgetLogicalWidth - RootMarginLeft - ArtWidth - TextMarginLeft - RightZoneWidth - RootMarginRight;

    /// <summary>
    /// The same, for when the right zone is empty and the text can have it.
    /// </summary>
    /// <remarks>
    /// 150px is around twenty-five characters, which is the tightest thing about the
    /// inline lyric. With the bars switched off the zone beside it is drawing nothing at
    /// all, so the text takes the room — over half as much again — rather than fading
    /// out in front of empty space.
    /// </remarks>
    private const double WideTextWidth = AvailableTextWidth + RightZoneWidth;

    /// <summary>The width the text area is currently laid out to, animation aside.</summary>
    private double _textWidth = AvailableTextWidth;

    private Brush? _edgeFade;

    private readonly TaskbarTracker _tracker;
    private readonly MediaSessionService _media;
    private readonly Theme _theme;
    private readonly LoopbackAnalyzer _analyzer;
    private readonly SettingsStore _settings;
    private readonly BarColorResolver _barColor;
    private readonly LyricsService _lyrics;
    private readonly DispatcherTimer _lyricPoll;

    /// <summary>
    /// Delays hiding so brief taskbar transitions don't flash the widget.
    /// </summary>
    /// <remarks>
    /// Explorer restarts and auto-hide state changes momentarily report the
    /// taskbar as unavailable — measured at roughly 17ms — and track changes can
    /// publish a null in the gap between songs. Hiding immediately turns each of
    /// those into a visible blink. Showing is never delayed.
    /// </remarks>
    private readonly DispatcherTimer _hideDebounce;

    /// <summary>
    /// Puts the widget back after Show Desktop takes it off screen.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Show Desktop does nothing to this window that can be observed. Measured while
    /// it was active: <c>WS_VISIBLE</c> still set, not iconic, <c>WS_EX_TOPMOST</c>
    /// still set, DWM reporting it uncloaked, and its position in the z-order
    /// unchanged and still above <c>Shell_TrayWnd</c>. It simply stops being
    /// composited, because the shell's own windows are the only ones exempt.
    /// </para>
    /// <para>
    /// Nothing about that is a state change, so the tracker has nothing to report and
    /// the widget stays gone — until something unrelated moves the taskbar and the
    /// placement runs again, which is why clicking the taskbar brings it back. A bare
    /// <c>SetWindowPos</c> restores it immediately, even while the desktop is still
    /// showing, so the fix is to keep issuing one rather than to wait to be told.
    /// </para>
    /// <para>
    /// The interval was a second for a while, because at 400ms the widget flickered
    /// whenever a taskbar item was clicked. That turned out to be the tick's fault
    /// rather than the interval's: each one re-placed the window in full, and clicking
    /// a taskbar item raises <c>Shell_TrayWnd</c> and hands focus elsewhere, so a
    /// reposition landing inside that reorder showed. Slowing the timer only made the
    /// collision rarer. <see cref="Reassert"/> now asks for the z-order and nothing
    /// else, which is what lets this run at 400ms and leave no visible gap.
    /// </para>
    /// </remarks>
    private readonly DispatcherTimer _reassert;

    /// <summary>
    /// A test for the app's own flyout being on screen, or null before one is given.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The tray menu opens above everything and <see cref="Reassert"/> put the widget
    /// back on top of it one tick later. Measured on a bottom taskbar: the flyout was
    /// first in the topmost band the instant it appeared, and behind both the widget
    /// and the lyrics panel 400ms after that. The panel rides up too because a
    /// <c>SetWindowPos</c> raising an owned window carries its owner with it, and
    /// everything Barline puts on the taskbar is owned by <c>Shell_TrayWnd</c>.
    /// </para>
    /// <para>
    /// A question asked each tick rather than a timer stopped and started, so there is
    /// nothing to turn back on. However the flyout ends, the next tick asks again and
    /// the widget resumes by itself.
    /// </para>
    /// </remarks>
    private Func<bool>? _flyoutOpen;

    private uint _taskbarCreatedMessage;
    private IntPtr _hwnd;
    private IntPtr _ownerHandle;
    private TrackInfo? _track;
    /// <summary>Carries the widget across when its end of the taskbar moves.</summary>
    private readonly Slide _slide = new();

    /// <summary>The placement the widget is currently sitting at, if it is on screen.</summary>
    private RECT _placedAgainst;
    private int _placedX;
    private bool _onScreen;

    private bool _hovered;
    private bool _visualizerEnabled = true;

    /// <summary>Raised on right-click, so the host can show the tray menu.</summary>
    public event EventHandler? ContextMenuRequested;

    /// <summary>
    /// Art for the track on display, or null when nothing is playing. Lets the
    /// settings window preview the album-art color mode against the same cover the
    /// widget is currently showing.
    /// </summary>
    public ImageSource? CurrentAlbumArt => _track?.AlbumArt;

    public event EventHandler? AlbumArtChanged;

    /// <summary>The widget's window handle, once it has one; the sky keeps itself under it.</summary>
    internal IntPtr WidgetHandle => _hwnd;

    public OverlayWindow(
        TaskbarTracker tracker,
        MediaSessionService media,
        Theme theme,
        LoopbackAnalyzer analyzer,
        SettingsStore settings,
        LyricsService lyrics)
    {
        _tracker = tracker;
        _media = media;
        _theme = theme;
        _analyzer = analyzer;
        _settings = settings;
        _lyrics = lyrics;
        _barColor = new BarColorResolver(theme, settings);

        InitializeComponent();

        _lyricPoll = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = LyricPollInterval,
        };
        _lyricPoll.Tick += (_, _) => UpdateLyricLine();

        _lyrics.Changed += OnLyricsChanged;

        _hideDebounce = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(150),
        };
        _hideDebounce.Tick += (_, _) =>
        {
            _hideDebounce.Stop();
            HideNow();
        };

        // Short enough that Show Desktop never visibly takes the widget: sampled 400ms
        // after the keystroke it is already back. A second was necessary only while
        // each tick re-placed the window; now that a tick asks for nothing but the
        // z-order, the collision that made this flicker has much less to collide with.
        //
        // This is polling, so the price was measured rather than assumed. A full
        // placement cost around 0.9ms, since a layered window goes through composition
        // every time; the call issued now does strictly less than that, so 0.2% of one
        // core is a ceiling rather than a figure. Against it, the visualizer is already
        // using 20-odd percent whenever the widget is up, and nothing playing means
        // nothing drawn and no call at all.
        _reassert = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(400),
        };
        _reassert.Tick += (_, _) => Reassert();
        _reassert.Start();

        // Pull-based: the visualizer samples the latest spectrum once per frame.
        // Returning false (no capture, or silence) drops it back to decorative motion.
        Bars.LevelSource = levels => _analyzer.TryGetLevels(levels);

        // Assigned once. The resolver animates this brush's color in place, so the
        // visualizer never sees its color change and needs no notification.
        Bars.BarBrush = _barColor.Brush;

        // The cover's own transforms, inside the host the float moves: one for the pop
        // when the song changes, one for the bounce on the beat.
        ArtLayer.RenderTransformOrigin = new Point(0.5d, 0.5d);
        ArtLayer.RenderTransform = new TransformGroup { Children = { _coverPop, _coverBounce } };
        TitleStack.RenderTransform = _titleRise;

        ApplyVisualizerPlacement();
        ApplyBarCount();
        ApplyFloat();
        ApplyGlows();
        ApplyControlsPlacement();

        PreviousButton.Click += (_, _) => _ = _media.SkipPreviousAsync();
        PlayPauseButton.Click += (_, _) => _ = _media.TogglePlayPauseAsync();
        NextButton.Click += (_, _) => _ = _media.SkipNextAsync();

        _tracker.Changed += (_, state) => Apply(state);
        _media.TrackChanged += (_, track) => SetTrack(track);
        _theme.Changed += (_, _) => ApplyTheme();
        _settings.Changed += (_, _) =>
        {
            ApplyBarColor();
            ApplyVisualizerPlacement();
            ApplyBarCount();
            ApplyFloat();
            ApplyGlows();
            ApplyControlsPlacement();

            // Turning lyrics on mid-track has to start a lookup that would otherwise
            // not happen until the next song, and turning them off has to take the
            // panel down — which the poll cannot do, because switching off is exactly
            // what stops the poll. Both are handled here, before polling is reassessed.
            _lyrics.SetTrack(_track, _media.Clock.Duration);
            ApplyLyricAppearance();
            UpdateLyricLine();
            UpdateLyricPolling();
        };

        // Fix the text area to the real available width so its clip and fade mask
        // map to the visible region (the lines inside render full-width and clip).
        ApplyTextWidth(animate: false);

        // Recompute the overflow fade when a line's text changes; SetTrack also
        // triggers it. SizeChanged covers first layout and DPI changes.
        TitleText.SizeChanged += (_, _) => UpdateTextFades();
        ArtistText.SizeChanged += (_, _) => UpdateTextFades();

        // Clip the text only where it has to be clipped: at the right edge, where it
        // meets the bars or the transport controls. A plain ClipToBounds also cut the
        // top and bottom at the height of the title and artist, which chopped a larger
        // lyric, its glow, and descenders and accents that reach past the line box.
        TextArea.SizeChanged += (_, _) => UpdateTextClip();

        // The taskbar's height decides how many lyric lines fit.
        Root.SizeChanged += (_, e) => { if (e.HeightChanged) ApplyLyricSize(); };
        UpdateTextClip();

        ApplyTheme();
        ApplyLyricAppearance();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;

        // WS_EX_NOACTIVATE  - clicking the widget never steals focus from the
        //                     user's active app.
        // WS_EX_TOOLWINDOW  - keeps the widget out of Alt+Tab.
        var ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        ex |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex));

        // Explorer broadcasts this when it restarts; it is the signal to
        // re-acquire the taskbar handle.
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);

        Apply(_tracker.Current);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreatedMessage != 0 && (uint)msg == _taskbarCreatedMessage)
        {
            _tracker.HandleTaskbarRecreated();
        }
        else if (msg == WM_SETTINGCHANGE)
        {
            // Theme and accent changes arrive here (as ImmersiveColorSet).
            _theme.Refresh();
        }
        else if (msg == WM_DISPLAYCHANGE)
        {
            // A monitor arrived or left, so which taskbar to ride is open again and
            // not just where to sit on it.
            Dispatcher.BeginInvoke(new Action(_tracker.HandleDisplayChange));
        }
        else if (msg == WM_DPICHANGED)
        {
            // Let WPF finish its own DPI bookkeeping first, then re-place.
            Dispatcher.BeginInvoke(new Action(() => Apply(_tracker.Current)));
        }

        return IntPtr.Zero;
    }

    // ---- Hover -------------------------------------------------------------

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        SetHovered(true);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        SetHovered(false);
    }

    /// <summary>
    /// Crossfades the visualizer and the transport controls in place. Both live in
    /// the same fixed-width zone, so nothing moves — only opacity changes.
    /// </summary>
    private void SetHovered(bool hovered)
    {
        if (_hovered == hovered) return;
        _hovered = hovered;

        TransportPanel.IsHitTestVisible = hovered;
        Fade(TransportPanel, hovered ? 1d : 0d);
        Fade(Bars, hovered ? 0d : BarsOpacity);

        // The transport controls are about to occupy the right zone, so the text gives
        // it back for as long as they are there.
        ApplyTextWidth(animate: true);

        // Hovering is how you ask what is playing, so the title comes back while the
        // pointer is over the widget and the lyric steps aside.
        UpdateTextLayer();
    }

    /// <summary>
    /// Whether the lyric, rather than the title and artist, is currently shown.
    /// </summary>
    /// <remarks>
    /// Tracked so this can be called on every lyric poll — ten times a second — without
    /// starting a fresh animation each time to say what is already true.
    /// </remarks>
    private bool? _lyricShown;

    /// <summary>
    /// Crossfades between the lyric line and the title/artist pair.
    /// </summary>
    /// <remarks>
    /// The lyric only takes the space when there is genuinely something to show. A
    /// track with no lyrics, an instrumental passage between lines, lyrics moved out to
    /// the panel, or a paused widget all fall back to the title rather than leaving a
    /// line of a song nobody is playing sitting there.
    /// </remarks>
    private void UpdateTextLayer()
    {
        bool showLyrics = !_hovered && _track?.IsPlaying == true && _lyricLine.Length > 0;

        if (_lyricShown == showLyrics) return;
        _lyricShown = showLyrics;

        Fade(LyricsLayer, showLyrics ? 1d : 0d);
        Fade(TitleText, showLyrics ? 0d : 1d);
        Fade(ArtistText, showLyrics ? 0d : 1d);

        // The text on screen just changed from one layer to the other, so the edge fade,
        // the bars that follow it and a text-matched bar count all need asking again.
        UpdateTextFades();
        UpdateWordSweep();
    }

    // ---- Bars that follow the text -------------------------------------------

    private bool BarsFollowText =>
        _settings.Current.VisualizerPlacement == VisualizerPlacement.AfterText;

    /// <summary>
    /// Widest the text may get while the bars follow it: the whole of the text and
    /// right-zone space, less the row of bars and the gap in front of it.
    /// </summary>
    private double FollowingTextWidth =>
        Math.Max(40d, WideTextWidth - Bars.Width - _settings.Current.VisualizerGap);

    /// <summary>Current left offset of the bars in follow mode, animation aside.</summary>
    private double _barsOffset = double.NaN;

    /// <summary>
    /// The text's width with the bars in their fixed place: what the right-hand zone
    /// leaves, or less when the row is longer than the zone.
    /// </summary>
    private double FixedTextWidth =>
        Math.Max(40d, WideTextWidth - Math.Max(RightZoneWidth, Bars.Width + 6d));

    private bool BarsBehind =>
        _settings.Current.VisualizerPlacement == VisualizerPlacement.Behind;

    /// <summary>The bars' opacity from the settings, 0..1.</summary>
    private double BarsOpacity => _settings.Current.VisualizerOpacity / 100d;

    /// <summary>
    /// Puts the bars in their fixed zone, after the text, or spread behind the whole
    /// widget, as the setting says.
    /// </summary>
    private void ApplyVisualizerPlacement()
    {
        var growth = _settings.Current.VisualizerGrowth;
        Bars.Growth = growth;

        if (BarsBehind)
        {
            // Across the whole row and under everything in it, flush against the
            // taskbar edge they grow from.
            Grid.SetColumn(Bars, 0);
            Grid.SetColumnSpan(Bars, 3);
            Panel.SetZIndex(Bars, -1);
            Bars.HorizontalAlignment = _settings.Current.VisualizerAlignment switch
            {
                VisualizerAlignment.Left => HorizontalAlignment.Left,
                VisualizerAlignment.Right => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Center,
            };
            Bars.VerticalAlignment = growth switch
            {
                VisualizerGrowth.Up => VerticalAlignment.Bottom,
                VisualizerGrowth.Down => VerticalAlignment.Top,
                _ => VerticalAlignment.Center,
            };
            // Reach out past the widget's own inner margin, so a row anchored to an end
            // is flush with the edge of the widget, and so of the taskbar, rather than
            // starting where the cover does. Centered rows are unaffected.
            Bars.BeginAnimation(MarginProperty, null);
            Bars.Margin = new Thickness(-RootMarginLeft, 0, -RootMarginRight, 0);
            _barsOffset = double.NaN;
            return;
        }

        Panel.SetZIndex(Bars, 0);
        Bars.VerticalAlignment = VerticalAlignment.Center;

        if (BarsFollowText)
        {
            Grid.SetColumn(Bars, 1);
            Grid.SetColumnSpan(Bars, 2);
            Bars.HorizontalAlignment = HorizontalAlignment.Left;
            _barsOffset = double.NaN;
            UpdateBarsPlacement(animate: false);
        }
        else
        {
            // Centered in the right-hand zone while the row fits it; a longer row is
            // kept against the widget's right edge and reaches back toward the text,
            // which gives way by the same amount (see FixedTextWidth).
            Grid.SetColumn(Bars, 1);
            Grid.SetColumnSpan(Bars, 2);
            Bars.HorizontalAlignment = HorizontalAlignment.Right;
            Bars.BeginAnimation(MarginProperty, null);
            Bars.Margin = new Thickness(0, 0, Math.Max(0d, (RightZoneWidth - Bars.Width) / 2d), 0);
            _barsOffset = double.NaN;
        }
    }

    /// <summary>
    /// In follow mode, moves the bars to just past the end of the text on screen.
    /// </summary>
    /// <remarks>
    /// Measured against the lyric when it is the layer showing, and against the longer
    /// of the title and artist otherwise, and never past the width the text is allowed,
    /// so a clipped line still leaves the bars where they fit.
    /// </remarks>
    /// <summary>How far the bars are currently pushed down to meet the lyric's letters.</summary>
    private double _barsDrop;

    /// <summary>
    /// How far below the middle of its line box the lyric's letters actually sit.
    /// </summary>
    /// <remarks>
    /// The line box is centered in the widget, but the ink is not centered in the line
    /// box: the space under the baseline for descenders, and lowercase letters being
    /// shorter than capitals, put the visible text lower. Bars centered on the box
    /// therefore looked too high beside it. This takes the middle of the letters as
    /// halfway between the x-height and cap-height centers, from the font's own
    /// metrics. Only for a single line; a wrapped block is centered as a whole.
    /// </remarks>
    private double LyricInkDrop()
    {
        // Wrapped, by running out of width or by being split over two lines on purpose.
        if (_lyricMaxLines >= 2 &&
            MeasureTextWidth(LyricsText, _shownLyric) > Math.Min(_textWidth, LyricsText.MaxWidth) + 1d)
            return 0d;

        var family = LyricsText.FontFamily;
        double size = LyricsText.FontSize;
        double lineHeight = LyricsText.LineHeight > 0 ? LyricsText.LineHeight : size * family.LineSpacing;

        var typeface = new Typeface(family, LyricsText.FontStyle, LyricsText.FontWeight, LyricsText.FontStretch);

        // With BlockLineHeight, WPF places the baseline at the same proportion of the
        // line height as the font's own baseline sits in its natural line spacing.
        double baseline = family.LineSpacing > 0
            ? lineHeight * (family.Baseline / family.LineSpacing)
            : lineHeight * 0.8d;

        double inkMiddle = baseline - (size * (typeface.CapsHeight + typeface.XHeight) / 4d);

        return Math.Round(inkMiddle - (lineHeight / 2d), 1);
    }

    private void UpdateBarsPlacement(bool animate)
    {
        if (!BarsFollowText) return;

        double textWidth = _lyricShown == true
            ? MeasureLyricWidth()
            : Math.Max(MeasureTextWidth(TitleText), MeasureTextWidth(ArtistText));

        double offset = TextMarginLeft
            + Math.Min(textWidth, FollowingTextWidth)
            + _settings.Current.VisualizerGap;

        double drop = _lyricShown == true ? LyricInkDrop() : 0d;

        if (!double.IsNaN(_barsOffset) &&
            Math.Abs(offset - _barsOffset) < 0.5d &&
            Math.Abs(drop - _barsDrop) < 0.5d) return;

        bool first = double.IsNaN(_barsOffset);
        _barsOffset = offset;
        _barsDrop = drop;

        // Shifted down by the drop: equal and opposite top and bottom margins move a
        // centered element without changing the space it is given.
        var target = new Thickness(offset, drop, 0, -drop);

        if (animate && !first)
        {
            var animation = new ThicknessAnimation(target, TimeSpan.FromMilliseconds(Motion.NormalMs))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            Bars.BeginAnimation(MarginProperty, animation);
        }
        else
        {
            Bars.BeginAnimation(MarginProperty, null);
            Bars.Margin = target;
        }
    }

    /// <summary>
    /// Sizes the text area to whatever the right zone is not using.
    /// </summary>
    /// <remarks>
    /// Animated rather than snapped, because the transport controls it yields to are
    /// themselves fading in over the same 150ms — a hard resize under a soft crossfade
    /// reads as a glitch.
    /// </remarks>
    private void ApplyTextWidth(bool animate)
    {
        // The transport controls always win: they are drawn in that space, and text
        // running under them would be unreadable and look broken.
        double target =
            _hovered ? (ControlsFollowText ? HoveredFollowingTextWidth : AvailableTextWidth)
            : !_visualizerEnabled ? WideTextWidth
            : BarsBehind ? WideTextWidth
            : BarsFollowText ? FollowingTextWidth
            : FixedTextWidth;

        if (animate && Math.Abs(target - _textWidth) < 0.5d) return;
        _textWidth = target;

        if (animate)
        {
            var animation = new DoubleAnimationUsingKeyFrames();
            animation.KeyFrames.Add(new SplineDoubleKeyFrame(
                target,
                KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(Motion.FastMs)),
                Motion.Standard));

            TextArea.BeginAnimation(WidthProperty, animation);
        }
        else
        {
            TextArea.BeginAnimation(WidthProperty, null);
            TextArea.Width = target;
        }

        UpdateTextFades();
    }

    private static void Fade(UIElement element, double to)
    {
        var animation = new DoubleAnimationUsingKeyFrames();
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(
            to,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(Motion.FastMs)),
            Motion.Standard));

        element.BeginAnimation(OpacityProperty, animation);
    }

    // ---- Click-to-focus ----------------------------------------------------

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);

        // Transport buttons handle their own clicks; only the art/text area
        // should bring the player forward.
        if (IsWithinTransport(e.OriginalSource as DependencyObject))
            return;

        SourceAppActivator.TryActivate(_track?.SourceAppId);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        e.Handled = true;

        // Right-clicking the widget opens the same menu as the tray icon — the
        // widget has no other chrome to hang settings off.
        ContextMenuRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Hides the bars while leaving hover controls intact, for users who want the
    /// widget purely informational.
    /// </summary>
    public bool VisualizerEnabled
    {
        get => _visualizerEnabled;
        set
        {
            if (_visualizerEnabled == value) return;
            _visualizerEnabled = value;
            Bars.Visibility = value ? Visibility.Visible : Visibility.Collapsed;

            // The zone the bars were in is now empty, and the text is the thing in this
            // layout that is genuinely short of room.
            ApplyTextWidth(animate: true);
        }
    }

    private bool IsWithinTransport(DependencyObject? node)
    {
        while (node is not null)
        {
            if (ReferenceEquals(node, TransportPanel)) return true;
            node = node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) : null;
        }
        return false;
    }

    // ---- Content -----------------------------------------------------------

    /// <summary>Applies a track to the view. Also the injection point for demo mode.</summary>
    internal void SetTrack(TrackInfo? track)
    {
        // Compared before the assignment: metadata ticks arrive far more often than
        // the track changes, and re-announcing the same cover would make the settings
        // window re-extract its palette several times a second.
        bool artChanged = !ReferenceEquals(_track?.AlbumArt, track?.AlbumArt);

        bool songChanged = _track is not null && track is not null &&
            (_track.Title != track.Title || _track.Artist != track.Artist);

        _track = track;

        if (songChanged && _settings.Current.SongChangeAnimation) AnimateSongChange();

        bool hasArt = track?.AlbumArt is not null;
        ArtBrush.ImageSource = track?.AlbumArt;
        ArtLayer.Visibility = hasArt ? Visibility.Visible : Visibility.Collapsed;
        ArtFallbackGlyph.Visibility = hasArt ? Visibility.Collapsed : Visibility.Visible;

        // In album-art mode the bar color is part of the track's identity, so it is
        // resolved here rather than only on theme changes.
        ApplyBarColor();

        TitleText.Text = track?.Title ?? string.Empty;
        ArtistText.Text = track?.Artist ?? string.Empty;

        // ActualWidth is only valid after the next layout pass, so defer.
        Dispatcher.BeginInvoke(new Action(UpdateTextFades), DispatcherPriority.Loaded);

        // The clock is anchored by the session service before this runs, so the
        // duration is already the new track's.
        _lyrics.SetTrack(track, _media.Clock.Duration);
        UpdateLyricLine();
        UpdateLyricPolling();

        bool playing = track?.IsPlaying == true;
        Bars.IsActive = playing;
        // Lets the capture watchdog distinguish a real stall from ordinary silence.
        _analyzer.ExpectingAudio = playing;
        PlayPauseGlyph.Data = (Geometry)FindResource(playing ? "PauseGeometry" : "PlayGeometry");

        // Sources advertise different capabilities — a podcast app may offer no
        // "previous", a radio stream neither. Drive the buttons from what the
        // session actually reports rather than assuming.
        PreviousButton.IsEnabled = track?.CanGoPrevious == true;
        NextButton.IsEnabled = track?.CanGoNext == true;
        PlayPauseButton.IsEnabled = track?.CanPlayPause == true;

        // Nothing playing means nothing to show. Hiding entirely is better than
        // an empty shell, and it gives the taskbar its space back.
        Apply(_tracker.Current);

        UpdateGlowPulse();

        if (artChanged)
        {
            UpdateLyricArtColor();
            ApplyBackground();
            AlbumArtChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Works out the album art's color for lyrics that take their text or glow color
    /// from it: the same seed the bars use, made readable against the taskbar the same
    /// way. Restyles the widget and the panel only when it actually changes. A cover with
    /// no color gets its gray instead, for the taskbar effects.
    /// </summary>
    private void UpdateLyricArtColor()
    {
        Color? color = null;
        var seed = AlbumArtPalette.TryExtractSeed(_track?.AlbumArt);

        if (seed is { } found)
            color = Legibility.TryCoerce(found, _theme.BackdropEstimate, !_theme.IsLight) ?? found;

        // Set even when the color stays the same: two colorless covers in a row both have
        // no color, but not the same lightness.
        LyricsTypography.ArtGray =
            seed is null && AlbumArtPalette.TryExtractLightness(_track?.AlbumArt) is { } lightness
                ? ColorMath.FromHsl(0d, 0d, lightness)
                : null;

        if (color == LyricsTypography.ArtColor) return;
        LyricsTypography.ArtColor = color;

        ApplyLyricAppearance();
        _panel?.RefreshAppearance();

        // The title and cover glows take the cover's color too.
        ApplyGlows();
    }

    /// <summary>
    /// Fades the right edge of the text area, but only when the title or artist
    /// actually overflows the available width. A line that fits never reaches the
    /// fade band, so this leaves short and medium titles untouched and softens only
    /// the ones that are genuinely clipped.
    /// </summary>
    private void UpdateTextFades()
    {
        if (_edgeFade is null) UpdateTextClip();

        // Only the layer on screen counts. Asking all three faded a lyric that fit,
        // because the title hidden behind it was too long.
        bool overflows = _lyricShown == true
            ? LyricOverflows()
            : MeasureTextWidth(TitleText) > _textWidth + 1d ||
              MeasureTextWidth(ArtistText) > _textWidth + 1d;

        TextArea.OpacityMask = overflows ? _edgeFade : null;

        UpdateBarsPlacement(animate: true);
        UpdateTextMatchedBars();
        UpdateControlsPlacement();
    }

    /// <summary>
    /// Room left above, below and to the left of the text area before anything is cut.
    /// The window is the taskbar's height, so in practice nothing vertical is lost; the
    /// left side reaches into the gap beside the album art for italic overhang and glow.
    /// </summary>
    private const double TextClipSlackVertical = 40d;
    private const double TextClipSlackLeft = TextMarginLeft - 2d;

    private void UpdateTextClip()
    {
        double width = TextArea.ActualWidth;
        double height = TextArea.ActualHeight;

        TextArea.Clip = new RectangleGeometry(new Rect(
            -TextClipSlackLeft,
            -TextClipSlackVertical,
            width + TextClipSlackLeft,
            height + (2d * TextClipSlackVertical)));

        // The overflow fade is pinned in absolute coordinates to the visible width. A
        // relative gradient maps to the content's bounds, and without ClipToBounds those
        // run to the end of an overflowing line, which would put the fade off screen.
        _edgeFade = new LinearGradientBrush(
            new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 0.82d),
                new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 1d),
            },
            new Point(0, 0),
            new Point(Math.Max(1d, width), 0))
        {
            MappingMode = BrushMappingMode.Absolute,
        };

        if (TextArea.OpacityMask is not null) TextArea.OpacityMask = _edgeFade;
    }

    /// <param name="text">
    /// What the line shows, when it is built from runs and its own Text does not say.
    /// </param>
    private static double MeasureTextWidth(TextBlock line, string? text = null) =>
        Format(line, text ?? line.Text).WidthIncludingTrailingWhitespace;

    private static FormattedText Format(TextBlock line, string text)
    {
        var typeface = new Typeface(line.FontFamily, line.FontStyle, line.FontWeight, line.FontStretch);
        double pixelsPerDip = VisualTreeHelper.GetDpi(line).PixelsPerDip;

        return new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            line.FlowDirection,
            typeface,
            line.FontSize,
            Brushes.Black,
            pixelsPerDip);
    }

    // ---- Wrapping the lyric ------------------------------------------------

    /// <summary>How many lines of lyric fit in the widget's height, at the current size.</summary>
    private int _lyricMaxLines = 1;

    /// <summary>
    /// Lets the lyric wrap onto as many lines as fit in the taskbar's height, when the
    /// type is small enough for two or more. At a size where only one fits it stays on
    /// one line and fades out at the edge, as before.
    /// </summary>
    /// <summary>Smallest size shrink-to-fit will go to before giving up and trimming.</summary>
    private const double MinFitFontSize = 8d;

    /// <summary>Height the lyric can use: the widget's, less a little breathing room.</summary>
    private double LyricHeightAvailable =>
        Math.Max(0d, (Root.ActualHeight > 0 ? Root.ActualHeight : ActualHeight) - 4d);

    /// <summary>How many lines of a given line height fit in the widget.</summary>
    private int LinesThatFit(double lineHeight) =>
        lineHeight > 0 && LyricHeightAvailable > 0
            ? Math.Max(1, (int)Math.Floor(LyricHeightAvailable / lineHeight))
            : 1;

    /// <summary>The width the lyric has whenever it is on screen (never while hovered).</summary>
    private double LyricWidthAvailable =>
        !_visualizerEnabled ? WideTextWidth
        : BarsBehind ? WideTextWidth
        : BarsFollowText ? FollowingTextWidth
        : FixedTextWidth;

    /// <summary>
    /// Sizes the lyric for the line on screen: the style's own size, or with
    /// shrink-to-fit on, the largest size up to it at which the whole line fits, on one
    /// line or wrapped onto as many as the height allows. Then lays it out to match.
    /// </summary>
    private void ApplyLyricSize()
    {
        var settings = _settings.Current;
        double size = settings.LyricsStyle.FontSize;

        bool twoLines = settings.LyricsPreferTwoLines && WordCount(_shownLyric) >= 2;

        // Two lines need a size at which two fit the taskbar's height. Shrinking to fit
        // is what is allowed to go there; without it the style's own size stands, and
        // two lines happen only if it is already small enough.
        if (twoLines && settings.LyricsShrinkToFit)
            size = Math.Min(size, LargestSizeForTwoLines(size));

        if (settings.LyricsShrinkToFit && _shownLyric.Length > 0)
            size = FitFontSize(size);

        double lineHeight = Math.Round(size * 1.3d);

        foreach (var block in new[] { LyricsText, LyricsHalo })
        {
            block.FontSize = size;
            block.LineHeight = lineHeight;
        }

        ApplyLyricWrapping();
        ApplyBalancedLines(twoLines);
    }

    private static int WordCount(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>The largest size, up to the given one, at which two lines fit the height.</summary>
    private double LargestSizeForTwoLines(double largest)
    {
        for (double size = largest; size > MinFitFontSize; size -= 0.5d)
        {
            if (LinesThatFit(Math.Round(size * 1.3d)) >= 2) return size;
        }

        return MinFitFontSize;
    }

    /// <summary>
    /// Splits the lyric over two lines of about equal width, when asked to and when two
    /// fit, by narrowing the text to the wider of the two halves.
    /// </summary>
    /// <remarks>
    /// The break goes at the word boundary that makes the longer half shortest, which is
    /// what reads as balanced. Left-aligned, so the narrowed text stays where the line
    /// would have started.
    /// </remarks>
    private void ApplyBalancedLines(bool twoLines)
    {
        double width = double.PositiveInfinity;

        if (twoLines && _lyricMaxLines >= 2)
        {
            string[] words = _shownLyric.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double best = double.PositiveInfinity;

            for (int split = 1; split < words.Length; split++)
            {
                double first = Format(LyricsText, string.Join(' ', words[..split])).Width;
                double second = Format(LyricsText, string.Join(' ', words[split..])).Width;
                best = Math.Min(best, Math.Max(first, second));
            }

            // Against the width the lyric has when it is on screen, not the current
            // one: a line arriving while hovered would otherwise be squeezed to the
            // hover width, wrap onto a third line, trim, and stay that way after.
            double room = Math.Max(1d, LyricWidthAvailable);

            if (!double.IsInfinity(best))
                width = WidenUntilItFits(Math.Min(best + 2d, room), room);
        }

        foreach (var block in new[] { LyricsText, LyricsHalo })
        {
            block.MaxWidth = width;
            block.HorizontalAlignment = HorizontalAlignment.Left;
        }

        // The width the bars and the text-matched count measure has just changed.
        UpdateTextFades();

    }

    /// <summary>
    /// The narrowest width, from the balanced one up to the room there is, at which the
    /// whole lyric lays out in the lines that fit, so it is never trimmed for being a
    /// pixel too narrow.
    /// </summary>
    private double WidenUntilItFits(double width, double room)
    {
        var formatted = Format(LyricsText, _shownLyric);
        double lineHeight = LyricsText.LineHeight > 0 ? LyricsText.LineHeight : LyricsText.FontSize * 1.3d;
        formatted.LineHeight = lineHeight;
        double allowed = (_lyricMaxLines * lineHeight) + 0.5d;

        for (double w = width; w < room; w += 2d)
        {
            formatted.MaxTextWidth = w;
            if (formatted.Height <= allowed) return w;
        }

        return room;
    }

    private double FitFontSize(double largest)
    {
        double width = LyricWidthAvailable;

        for (double size = largest; size > MinFitFontSize; size -= 0.5d)
        {
            if (Fits(size, width)) return size;
        }

        return Math.Min(largest, MinFitFontSize);
    }

    private bool Fits(double size, double width)
    {
        double lineHeight = Math.Round(size * 1.3d);
        int lines = LinesThatFit(lineHeight);

        var formatted = Format(LyricsText, _shownLyric);
        formatted.SetFontSize(size);

        if (lines < 2)
            return formatted.WidthIncludingTrailingWhitespace <= width + 0.5d;

        formatted.MaxTextWidth = Math.Max(1d, width);
        formatted.LineHeight = lineHeight;

        // A word too long for the width overhangs rather than breaking, so the width is
        // checked as well as the height.
        return formatted.Height <= (lines * lineHeight) + 0.5d
            && formatted.Width <= width + 0.5d;
    }

    private void ApplyLyricWrapping()
    {
        double lineHeight = LyricsText.LineHeight > 0 ? LyricsText.LineHeight : LyricsText.FontSize * 1.3d;
        int lines = LinesThatFit(lineHeight);
        _lyricMaxLines = lines;

        bool wrap = lines >= 2;

        foreach (var block in new[] { LyricsText, LyricsHalo })
        {
            block.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
            block.TextTrimming = wrap ? TextTrimming.CharacterEllipsis : TextTrimming.None;
            block.MaxHeight = wrap ? lines * lineHeight : double.PositiveInfinity;
        }

        UpdateTextFades();
    }

    /// <summary>
    /// Width of the lyric as drawn: its single-line width, or the widest of its wrapped
    /// lines when it wraps.
    /// </summary>
    private double MeasureLyricWidth()
    {
        if (_lyricMaxLines < 2) return MeasureTextWidth(LyricsText, _shownLyric);
        if (_shownLyric.Length == 0) return 0d;

        var formatted = Format(LyricsText, _shownLyric);
        formatted.MaxTextWidth = Math.Max(1d, Math.Min(_textWidth, LyricsText.MaxWidth));
        formatted.MaxLineCount = _lyricMaxLines;
        formatted.Trimming = TextTrimming.CharacterEllipsis;

        if (LyricsText.LineHeight > 0) formatted.LineHeight = LyricsText.LineHeight;

        return formatted.Width;
    }

    /// <summary>Whether the lyric runs past its width; never, once it wraps.</summary>
    private bool LyricOverflows() =>
        _lyricMaxLines < 2 && MeasureTextWidth(LyricsText, _shownLyric) > _textWidth + 1d;

    private void ApplyTheme()
    {
        // Swapping the resources updates everything bound with DynamicResource,
        // including the button template's hover and pressed fills.
        Resources["TextPrimaryBrush"] = _theme.TextPrimary;
        Resources["TextSecondaryBrush"] = _theme.TextSecondary;
        Resources["TextTertiaryBrush"] = _theme.TextTertiary;
        Resources["SubtleHoverBrush"] = _theme.SubtleHover;
        Resources["SubtlePressedBrush"] = _theme.SubtlePressed;
        Resources["ArtPlaceholderBrush"] = _theme.ArtPlaceholder;

        // Every color mode is theme-dependent: the default token switches outright,
        // and the corrected modes are measured against the new taskbar material.
        ApplyBarColor();

        // So is the lyric's album-art color.
        UpdateLyricArtColor();
    }

    // ---- Lyrics ------------------------------------------------------------

    /// <summary>
    /// Ten times a second. Lines change every few seconds, so a render-rate loop
    /// would be spending frames to re-decide the same answer; the word-level sweep
    /// is what will need one, and it does not exist yet.
    /// </summary>
    private static readonly TimeSpan LyricPollInterval = TimeSpan.FromMilliseconds(100);

    private string _lyricLine = string.Empty;

    private void OnLyricsChanged(object? sender, EventArgs e)
    {
        // A new document invalidates the line on screen even mid-track, since the
        // lookup may have completed after playback started.
        UpdateLyricLine();
        UpdateLyricPolling();
    }

    /// <summary>
    /// Runs the poll only while it can change something: timed lyrics, playing, and
    /// visible. A paused or lyric-less widget costs nothing.
    /// </summary>
    private LyricsPanel? _panel;

    /// <summary>
    /// Hands the widget the panel to drive. Both need the same poll and the same
    /// position, so one timer serves them rather than each running its own.
    /// </summary>
    public void AttachPanel(LyricsPanel panel) => _panel = panel;

    private void UpdateLyricPolling()
    {
        bool wanted =
            _settings.Current.LyricsEnabled &&
            _lyrics.Current.IsSynced &&
            !_lyrics.Current.IsEmpty &&
            _track?.IsPlaying == true;

        if (wanted == _lyricPoll.IsEnabled) return;

        if (wanted) _lyricPoll.Start();
        else _lyricPoll.Stop();
    }

    private void UpdateLyricLine()
    {
        var document = _lyrics.Current;

        _panel?.Update(_track?.IsPlaying == true);

        var style = _settings.Current.LyricsStyle;
        string line = string.Empty;
        int index = -1;

        // Only timed lyrics can follow playback, and only the inline mode draws them
        // here — in panel mode the widget keeps showing the title.
        if (document.IsSynced &&
            _media.Clock.IsUsable &&
            _settings.Current.LyricsEnabled &&
            style.Display == LyricsDisplayMode.Inline)
        {
            index = document.IndexAt(LyricPosition() + LyricsTypography.LineLead(_settings.Current));
            if (index >= 0) line = document.Lines[index].Text;
        }

        line = LyricsTypography.Present(line, style);
        if (line.Length == 0) index = -1;

        // The index as well as the text: a chorus repeats its lines word for word, and
        // in word mode each repeat needs its own timing.
        if (line != _lyricLine || index != _lyricIndex)
        {
            _lyricLine = line;
            _lyricIndex = index;
            ShowLyric(line, index);
        }

        // Outside the guard on purpose. Which layer should be showing does not depend
        // only on the text: moving lyrics to the panel and pausing both leave the line
        // exactly as it was and still mean the title belongs back on screen.
        UpdateTextLayer();
        UpdateWordSweep();
        UpdateGlowPulse();
    }

    // ---- Media controls --------------------------------------------------------

    /// <summary>Width of the three transport buttons side by side.</summary>
    private const double TransportWidth = 84d;

    private bool ControlsFollowText =>
        _settings.Current.ControlsPlacement == VisualizerPlacement.AfterText;

    /// <summary>
    /// The title's width while hovered with the controls following it: the whole text
    /// and right-hand space, less the controls and the gap before them.
    /// </summary>
    private double HoveredFollowingTextWidth =>
        Math.Max(40d, WideTextWidth - TransportWidth - _settings.Current.VisualizerGap);

    /// <summary>Puts the controls in their fixed spot, or after the title.</summary>
    private void ApplyControlsPlacement()
    {
        if (ControlsFollowText)
        {
            Grid.SetColumn(TransportPanel, 1);
            Grid.SetColumnSpan(TransportPanel, 2);
            TransportPanel.HorizontalAlignment = HorizontalAlignment.Left;
            UpdateControlsPlacement();
        }
        else
        {
            Grid.SetColumn(TransportPanel, 2);
            Grid.SetColumnSpan(TransportPanel, 1);
            TransportPanel.HorizontalAlignment = HorizontalAlignment.Center;
            TransportPanel.Margin = new Thickness(0);
        }

        ApplyTextWidth(animate: false);
    }

    /// <summary>
    /// In follow mode, sets the controls just past the end of the title or artist,
    /// whichever is longer, since that is what shows while they do.
    /// </summary>
    private void UpdateControlsPlacement()
    {
        if (!ControlsFollowText) return;

        double title = Math.Max(MeasureTextWidth(TitleText), MeasureTextWidth(ArtistText));
        double offset = TextMarginLeft
            + Math.Min(title, HoveredFollowingTextWidth)
            + _settings.Current.VisualizerGap;

        TransportPanel.Margin = new Thickness(offset, 0, 0, 0);
    }

    /// <summary>
    /// Colors the play controls from the cover, readable against the taskbar, or hands
    /// them back to the theme.
    /// </summary>
    private void ApplyControlColors()
    {
        var buttons = new[] { PreviousButton, PlayPauseButton, NextButton };

        if (_settings.Current.ControlsArtColor && LyricsTypography.ArtColor is { } color)
        {
            BlendTo(_controlBrush, SolidColorBrush.ColorProperty, color);
            foreach (var button in buttons) button.Foreground = _controlBrush;
        }
        else
        {
            foreach (var button in buttons) button.ClearValue(ForegroundProperty);
        }
    }

    // ---- Title and cover glow ------------------------------------------------

    /// <summary>
    /// Puts a soft glow around the title and artist and around the cover, or takes it
    /// off, as the settings say.
    /// </summary>
    /// <remarks>
    /// A drop shadow with no offset, which leaves the text and the cover themselves sharp
    /// and draws only the halo behind them. Colored from the cover, made readable against
    /// the taskbar the same way the lyrics' album-art color is, and white when there is
    /// no cover to take a color from.
    /// </remarks>
    private void ApplyGlows()
    {
        var settings = _settings.Current;
        var color = LyricsTypography.ArtColor ?? Colors.White;

        _glowStrength = settings.GlowStrength / 100d;
        _glowSize = settings.GlowSize;

        // The cover is a solid square, so the same shadow is far denser around it than
        // around thin letters; it gets a little over half the text's share to read alike.
        // The effects are kept rather than rebuilt, so a new cover's color blends in.
        TitleText.Effect = settings.TitleGlow ? Glow(ref _titleGlow, color, _glowStrength) : null;
        ArtistText.Effect = settings.TitleGlow ? Glow(ref _artistGlow, color, _glowStrength * 0.8d) : null;
        ArtHost.Effect = settings.CoverGlow ? Glow(ref _coverGlow, color, _glowStrength * 0.6d) : null;

        ApplyControlColors();
        ApplyBackground();
        UpdateGlowPulse();
    }

    private DropShadowEffect? _titleGlow;
    private DropShadowEffect? _artistGlow;
    private DropShadowEffect? _coverGlow;
    private double _glowStrength;
    private double _glowSize;
    private readonly SolidColorBrush _controlBrush = new(Colors.White);

    /// <summary>How long a new cover's color takes to blend in across the widget.</summary>
    private static readonly Duration ColorBlend = TimeSpan.FromMilliseconds(800);

    private DropShadowEffect Glow(ref DropShadowEffect? effect, Color color, double opacity)
    {
        effect ??= new DropShadowEffect
        {
            ShadowDepth = 0d,
            Color = color,
            RenderingBias = RenderingBias.Quality,
        };

        effect.BlurRadius = _glowSize;
        effect.Opacity = opacity;
        BlendTo(effect, DropShadowEffect.ColorProperty, color);
        return effect;
    }

    /// <summary>
    /// Eases a color property to a new color, from wherever it is now, so a new cover
    /// washes over the old one instead of snapping.
    /// </summary>
    private static void BlendTo(Animatable target, DependencyProperty property, Color to)
    {
        if (target.GetValue(property) is Color now && now == to && !target.HasAnimatedProperties) return;

        target.BeginAnimation(property, new ColorAnimation(to, ColorBlend)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        });
    }

    // ---- Background --------------------------------------------------------

    private readonly SolidColorBrush _backdropBrush = new(Colors.Transparent);
    private ImageSource? _backdropArt;

    /// <summary>True when the widget sits at the right-hand end of its taskbar.</summary>
    private bool _atRightEnd;

    /// <summary>
    /// Paints what the settings ask for behind the widget: the cover's color, or the
    /// cover itself blurred, faded out toward the middle of the taskbar.
    /// </summary>
    private void ApplyBackground()
    {
        var settings = _settings.Current;
        var mode = settings.Background;

        if (mode == WidgetBackground.None || _track is null)
        {
            Fade(Backdrop, 0d);
            return;
        }

        // The fade runs away from the screen edge the widget is pinned to.
        double reach = settings.BackgroundReach / 100d;
        var mask = new LinearGradientBrush
        {
            StartPoint = new Point(_atRightEnd ? 1d : 0d, 0d),
            EndPoint = new Point(_atRightEnd ? 0d : 1d, 0d),
        };
        mask.GradientStops.Add(new GradientStop(Colors.Black, 0d));
        mask.GradientStops.Add(new GradientStop(Colors.Black, reach * 0.35d));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0x80, 0, 0, 0), reach * 0.7d));
        mask.GradientStops.Add(new GradientStop(Colors.Transparent, reach));
        mask.Freeze();
        Backdrop.OpacityMask = mask;

        bool gradient = mode == WidgetBackground.ArtGradient || _track.AlbumArt is null;

        BackdropFill.Background = _backdropBrush;
        BackdropFill.Visibility = gradient ? Visibility.Visible : Visibility.Collapsed;
        BackdropCover.Visibility = gradient ? Visibility.Collapsed : Visibility.Visible;
        BackdropCoverOld.Visibility = BackdropCover.Visibility;

        var seed = AlbumArtPalette.TryExtractSeed(_track.AlbumArt) ?? LyricsTypography.ArtColor ?? Colors.Gray;
        BlendTo(_backdropBrush, SolidColorBrush.ColorProperty, seed);

        if (!ReferenceEquals(_backdropArt, _track.AlbumArt))
        {
            // The old cover is laid over the new one and fades away, so they crossfade.
            if (BackdropCover.Fill is { } previous && _backdropArt is not null)
            {
                BackdropCoverOld.Fill = previous;
                BackdropCoverOld.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(1d, 0d, ColorBlend) { EasingFunction = new CubicEase() });
            }

            _backdropArt = _track.AlbumArt;
            BackdropCover.Fill = _backdropArt is null
                ? null
                : new ImageBrush(_backdropArt) { Stretch = Stretch.UniformToFill };
        }

        Fade(Backdrop, settings.BackgroundOpacity / 100d);
    }

    // ---- Song change -------------------------------------------------------

    /// <summary>
    /// Brings the new song in: the cover pops up from a little smaller, and the text
    /// rises into place as it fades in.
    /// </summary>
    private void AnimateSongChange()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var pop = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5d };
        var duration = TimeSpan.FromMilliseconds(520);

        _coverPop.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.6d, 1d, duration) { EasingFunction = pop });
        _coverPop.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.6d, 1d, duration) { EasingFunction = pop });
        ArtLayer.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0d, 1d, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });

        _titleRise.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(10d, 0d, duration) { EasingFunction = ease });
        TextArea.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0d, 1d, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease });
    }

    private readonly ScaleTransform _coverPop = new();
    private readonly ScaleTransform _coverBounce = new();
    private readonly TranslateTransform _titleRise = new();

    // ---- Floating ----------------------------------------------------------

    private bool _floating;
    private bool _floatBehind;

    /// <summary>How far each element rises and sinks either side of rest, in logical pixels.</summary>
    private const double FloatAmplitude = 2d;

    /// <summary>One full rise and fall.</summary>
    private static readonly TimeSpan FloatPeriod = TimeSpan.FromSeconds(3.6d);

    /// <summary>
    /// One full tilt one way and back. Deliberately not a multiple of the bob, so the
    /// two drift against each other and the motion never settles into an obvious loop.
    /// </summary>
    private static readonly TimeSpan TiltPeriod = TimeSpan.FromSeconds(5.3d);

    /// <summary>How far behind the element before it each one moves.</summary>
    private static readonly TimeSpan FloatStagger = TimeSpan.FromSeconds(0.35d);

    /// <summary>
    /// Sets the cover, the text and the bars each bobbing and tilting, a beat behind the
    /// one before, or puts them all back at rest.
    /// </summary>
    /// <remarks>
    /// The stagger turns three things moving into one wave running along the widget,
    /// left to right. Each tilts by a different amount — the small cover and the bars
    /// most, the long line of text least, since a degree at the end of 200 pixels is
    /// already a visible lean. All composition animations: no per-frame work of ours,
    /// though the window is redrawn while they run.
    /// </remarks>
    private void ApplyFloat()
    {
        bool wanted = _settings.Current.WidgetFloat;
        bool behind = BarsBehind;

        if (wanted == _floating && behind == _floatBehind) return;
        _floating = wanted;
        _floatBehind = behind;

        // Elements, in the order the wave reaches them, with how far each one tilts.
        var parts = new (UIElement Element, double Tilt, int Order)[]
        {
            (ArtHost, 3d, 0),
            (TextArea, 1.2d, 1),
            (Bars, 4d, 2),
            (TransportPanel, 2d, 2),
        };

        foreach (var (element, tilt, order) in parts)
        {
            // Bars spread behind the widget are part of the taskbar's edge, not
            // something hovering over it, so they stay put while the rest floats.
            if (!wanted || (behind && ReferenceEquals(element, Bars)))
            {
                element.RenderTransform = null;
                continue;
            }

            var rotate = new RotateTransform();
            var translate = new TranslateTransform();
            element.RenderTransformOrigin = new Point(0.5d, 0.5d);
            element.RenderTransform = new TransformGroup { Children = { rotate, translate } };

            var delay = TimeSpan.FromTicks(FloatStagger.Ticks * order);

            translate.BeginAnimation(TranslateTransform.YProperty,
                Swing(FloatAmplitude, FloatPeriod, delay));

            // The tilt starts a quarter-turn out of step with the bob, so an element
            // leans as it rises rather than both peaking together.
            rotate.BeginAnimation(RotateTransform.AngleProperty,
                Swing(tilt, TiltPeriod, delay + TimeSpan.FromTicks(TiltPeriod.Ticks / 4)));
        }
    }

    /// <summary>
    /// An endless sine swing between minus and plus an amplitude, starting from rest.
    /// </summary>
    /// <remarks>
    /// Keyframes rather than a from/to animation, because a from/to swing begins at one
    /// extreme: each element would jump there the moment its delay ran out. This one
    /// leaves from zero, the way a sine does, so a staggered start is seamless.
    /// </remarks>
    private static DoubleAnimationUsingKeyFrames Swing(double amplitude, TimeSpan period, TimeSpan delay)
    {
        TimeSpan At(double fraction) => TimeSpan.FromTicks((long)(period.Ticks * fraction));

        var swing = new DoubleAnimationUsingKeyFrames
        {
            BeginTime = delay,
            Duration = period,
            RepeatBehavior = RepeatBehavior.Forever,
        };

        swing.KeyFrames.Add(new EasingDoubleKeyFrame(amplitude, KeyTime.FromTimeSpan(At(0.25d)),
            new SineEase { EasingMode = EasingMode.EaseOut }));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(-amplitude, KeyTime.FromTimeSpan(At(0.75d)),
            new SineEase { EasingMode = EasingMode.EaseInOut }));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(0d, KeyTime.FromTimeSpan(period),
            new SineEase { EasingMode = EasingMode.EaseIn }));

        return swing;
    }

    // ---- Glow that pulses with the beat ------------------------------------

    private bool _pulsing;
    private double _pulse;
    private double[] _pulseLevels = [];
    private TimeSpan _pulseLast;

    /// <summary>
    /// Runs the per-frame pulse only while it shows: glow on and set to pulse, lyrics
    /// on, and something playing. Stopping it puts the glow back to steady.
    /// </summary>
    private void UpdateGlowPulse()
    {
        var style = _settings.Current.LyricsStyle;

        var settings = _settings.Current;
        bool playing = _track?.IsPlaying == true;

        bool lyricPulse =
            style.EffectPulse &&
            style.Effect == LyricsEffect.Glow &&
            settings.LyricsEnabled &&
            playing;

        bool beat = playing &&
            ((settings.GlowBeatPulse && (settings.TitleGlow || settings.CoverGlow)) ||
             settings.CoverBeatBounce);

        // Turning one of them off while the loop keeps running for the other puts
        // what it was driving back at rest.
        if (_lyricPulse && !lyricPulse) LyricsTypography.Pulse(LyricsHalo, style, null);
        if (_lyricPulse && !lyricPulse) _panel?.ApplyGlowPulse(null);
        if (_beatPulse && !beat) ApplyBeat(0d);
        _lyricPulse = lyricPulse;
        _beatPulse = beat;

        bool wanted = lyricPulse || beat;

        if (wanted == _pulsing) return;
        _pulsing = wanted;

        if (wanted)
        {
            _pulseLast = TimeSpan.Zero;
            CompositionTarget.Rendering += OnPulseRendering;
        }
        else
        {
            CompositionTarget.Rendering -= OnPulseRendering;
            _pulse = 0d;
            _beat = 0d;
        }
    }

    /// <summary>
    /// Follows the loudest of the lowest third of the bands — the bass — with a quick
    /// rise and a slower fall, so each hit swells the glow and it settles in between.
    /// </summary>
    private void OnPulseRendering(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs args || args.RenderingTime == _pulseLast) return;

        double dt = _pulseLast == TimeSpan.Zero
            ? 1d / 60d
            : Math.Clamp((args.RenderingTime - _pulseLast).TotalSeconds, 1d / 240d, 0.25d);
        _pulseLast = args.RenderingTime;

        int bands = Math.Max(1, _analyzer.BandCount);
        if (_pulseLevels.Length != bands) _pulseLevels = new double[bands];

        double target = 0d;
        if (_analyzer.TryGetLevels(_pulseLevels))
        {
            int bass = Math.Max(1, bands / 3);
            for (int i = 0; i < bass; i++)
                target = Math.Max(target, _pulseLevels[i]);
        }

        double tau = target > _pulse ? 0.04d : 0.25d;
        _pulse += (target - _pulse) * (1d - Math.Exp(-dt / tau));

        if (_lyricPulse)
        {
            LyricsTypography.Pulse(LyricsHalo, _settings.Current.LyricsStyle, _pulse);
            _panel?.ApplyGlowPulse(_pulse);
        }

        if (_beatPulse)
        {
            // The bands are levelled against the loudest one, so the bass sits near the
            // top most of the time. A beat is the bass jumping above its own recent
            // average, not the bass being loud.
            double bass = 0d;
            int count = Math.Max(1, Math.Min(_pulseLevels.Length, Math.Max(2, _pulseLevels.Length / 4)));
            for (int i = 0; i < count && i < _pulseLevels.Length; i++) bass += _pulseLevels[i];
            bass /= count;

            _bassAverage += (bass - _bassAverage) * (1d - Math.Exp(-dt / 0.45d));
            double hit = Math.Clamp((bass - _bassAverage) * 5d, 0d, 1d);

            double beatTau = hit > _beat ? 0.025d : 0.2d;
            _beat += (hit - _beat) * (1d - Math.Exp(-dt / beatTau));

            ApplyBeat(_beat);
        }
    }

    private bool _lyricPulse;
    private bool _beatPulse;
    private double _beat;
    private double _bassAverage;

    /// <summary>Swells the title and cover glows and bounces the cover with the beat.</summary>
    private void ApplyBeat(double level)
    {
        var settings = _settings.Current;
        double glow = settings.GlowBeatPulse ? level : 0d;

        void Swell(DropShadowEffect? effect, double share)
        {
            if (effect is null) return;
            effect.Opacity = Math.Min(1d, _glowStrength * share * (1d + glow * 0.9d));
            effect.BlurRadius = _glowSize * (1d + glow * 0.6d);
        }

        Swell(_titleGlow, 1d);
        Swell(_artistGlow, 0.8d);
        Swell(_coverGlow, 0.6d);

        double bounce = settings.CoverBeatBounce ? 1d + level * 0.08d : 1d;
        _coverBounce.ScaleX = bounce;
        _coverBounce.ScaleY = bounce;
    }

    /// <summary>The playback position lyrics follow: the player's, shifted by the offset setting.</summary>
    private TimeSpan LyricPosition() =>
        _media.Clock.PositionAt(DateTimeOffset.UtcNow)
        - TimeSpan.FromMilliseconds(_settings.Current.LyricsOffsetMs);

    // ---- Word-by-word in the widget ---------------------------------------

    /// <summary>Index of the line on screen in the current document, or -1.</summary>
    private int _lyricIndex = -1;

    /// <summary>The text actually on screen, which the bars and the overflow fade measure.</summary>
    private string _shownLyric = string.Empty;

    private IReadOnlyList<LyricWord> _lyricWords = [];
    private Run[] _lyricRuns = [];
    private int _activeLyricWord = -1;
    private bool _lyricSweeping;
    private readonly SolidColorBrush _activeLyricBrush = new();
    private SolidColorBrush _sungBrush = new(Colors.White);
    private SolidColorBrush _unsungBrush = new(Colors.White);

    /// <summary>
    /// Lays the line out as one run per word when word-by-word is on, so each can be
    /// lit as it is sung, the same way the panel does it. Otherwise one plain line.
    /// </summary>
    private void BuildLyricRuns(string line, int index)
    {
        var document = _lyrics.Current;
        var appearance = _settings.Current.LyricsStyle;

        LyricsText.Inlines.Clear();
        _lyricWords = [];
        _lyricRuns = [];
        _activeLyricWord = -1;

        bool words =
            _settings.Current.LyricsWordByWord &&
            line.Length > 0 &&
            index >= 0 &&
            index < document.Lines.Count;

        if (!words)
        {
            LyricsText.Text = line;
            return;
        }

        var source = document.Lines[index];

        // A file that timed its own words is always right; ours is an estimate.
        _lyricWords = source.Words ?? WordTiming.Estimate(source.Text, source.Start, document.EndOf(index));
        _lyricRuns = new Run[_lyricWords.Count];

        _sungBrush = new SolidColorBrush(LyricsTypography.TextColor(appearance));
        _unsungBrush = new SolidColorBrush(LyricsTypography.UnsungColor(appearance));

        var pieces = WordPieces(line, _lyricWords, appearance);

        for (int i = 0; i < _lyricWords.Count; i++)
        {
            _lyricRuns[i] = new Run(pieces[i])
            {
                Foreground = _unsungBrush,
            };
            LyricsText.Inlines.Add(_lyricRuns[i]);
        }

        PaintLyricWords();
    }

    /// <summary>
    /// Cuts the line into one piece per timed word, so the pieces put together are
    /// exactly the line as written.
    /// </summary>
    /// <remarks>
    /// Timed words are often syllables ("euro-", "pa-", "pa,"), so joining them with
    /// spaces showed "euro- pa- pa," for "euro-pa-pa,": wider than the line that was
    /// measured, which then wrapped onto a line too many and was cut off. Each piece
    /// runs from its word to the next one, taking the spacing between them with it.
    /// If a word cannot be found in the line, it falls back to joining with spaces.
    /// </remarks>
    internal static string[] WordPieces(string line, IReadOnlyList<LyricWord> words, LyricsAppearance appearance)
    {
        var pieces = new string[words.Count];
        var starts = new int[words.Count];
        int at = 0;

        for (int i = 0; i < words.Count; i++)
        {
            string word = LyricsTypography.Present(words[i].Text, appearance);
            int found = word.Length == 0 ? at : line.IndexOf(word, at, StringComparison.Ordinal);

            if (found < 0)
            {
                for (int j = 0; j < words.Count; j++)
                {
                    string w = LyricsTypography.Present(words[j].Text, appearance);
                    pieces[j] = j + 1 < words.Count ? w + " " : w;
                }

                return pieces;
            }

            starts[i] = i == 0 ? 0 : found;
            at = found + word.Length;
        }

        for (int i = 0; i < words.Count; i++)
        {
            int end = i + 1 < words.Count ? starts[i + 1] : line.Length;
            pieces[i] = line[starts[i]..end];
        }

        return pieces;
    }

    /// <summary>Colors the words for the current moment: sung, being sung, still to come.</summary>
    private void PaintLyricWords()
    {
        if (_lyricRuns.Length == 0) return;

        // A word starts lighting at its own start, not ahead of it: a lead on top of
        // the player's reported position made words visibly early.
        var position = LyricPosition();

        int active = -1;
        for (int i = 0; i < _lyricWords.Count; i++)
        {
            if (_lyricWords[i].Start <= position) active = i;
            else break;
        }

        if (active != _activeLyricWord)
        {
            _activeLyricWord = active;

            for (int i = 0; i < _lyricRuns.Length; i++)
            {
                _lyricRuns[i].Foreground = i < active ? _sungBrush
                    : i == active ? _activeLyricBrush
                    : _unsungBrush;
            }
        }

        if (active < 0) return;

        // Ease each word from unsung to sung as it starts, quickly, rather than across
        // its whole length: easing over the whole word only finished lighting it as the
        // next word began, which read as the highlight running a word behind.
        double progress = LyricsTypography.WordProgress(
            position,
            _lyricWords[active].Start,
            active + 1 < _lyricWords.Count ? _lyricWords[active + 1].Start : null);

        var a = _unsungBrush.Color;
        var b = _sungBrush.Color;
        _activeLyricBrush.Color = Color.FromArgb(
            (byte)(a.A + ((b.A - a.A) * progress)),
            (byte)(a.R + ((b.R - a.R) * progress)),
            (byte)(a.G + ((b.G - a.G) * progress)),
            (byte)(a.B + ((b.B - a.B) * progress)));
    }

    /// <summary>
    /// Runs the per-frame paint only while it can change something: words on screen,
    /// playing, and the lyric layer showing. Anything else costs nothing.
    /// </summary>
    private void UpdateWordSweep()
    {
        bool wanted =
            _lyricRuns.Length > 0 &&
            _track?.IsPlaying == true &&
            _lyricShown == true &&
            IsVisible;

        if (wanted == _lyricSweeping) return;
        _lyricSweeping = wanted;

        if (wanted) CompositionTarget.Rendering += OnLyricRendering;
        else CompositionTarget.Rendering -= OnLyricRendering;
    }

    private void OnLyricRendering(object? sender, EventArgs e) => PaintLyricWords();

    /// <summary>Bumped on every swap, so a fade that was overtaken does nothing when it ends.</summary>
    private int _lyricSwap;

    /// <summary>The line waiting for the current fade-out to finish.</summary>
    private string _pendingLyric = string.Empty;
    private int _pendingLyricIndex = -1;

    private bool _lyricFadingOut;

    /// <summary>
    /// Puts a new line on screen: faded out and back in when that is turned on and the
    /// lyric is actually showing, and swapped outright otherwise.
    /// </summary>
    /// <remarks>
    /// A change arriving while the old line is still fading out replaces what is
    /// waiting rather than starting over, so a run of quick lines cannot stack fades.
    /// </remarks>
    private void ShowLyric(string line, int index)
    {
        var settings = _settings.Current;

        bool animate =
            settings.LyricsFadeEnabled &&
            _lyricShown == true &&
            _shownLyric.Length > 0;

        if (!animate)
        {
            _lyricSwap++;
            _lyricFadingOut = false;
            LyricTransitions.Reset(LyricsSwap, 1d);
            LyricTransitions.Reset(LyricsGhost, 0d);
            SetLyricText(line, index);
            return;
        }

        if (settings.LyricsFadeStyle != LyricsFadeStyle.Sequential)
        {
            Crossfade(line, index, TimeSpan.FromMilliseconds(settings.LyricsFadeMs), settings.LyricsFadeStyle);
            return;
        }

        _pendingLyric = line;
        _pendingLyricIndex = index;
        if (_lyricFadingOut) return;

        // Coming from a slide or crossfade: clear what they left behind.
        LyricTransitions.Reset(LyricsGhost, 0d);
        LyricTransitions.Reset(LyricsSwap, LyricsSwap.Opacity);

        _lyricFadingOut = true;
        int swap = ++_lyricSwap;
        var half = TimeSpan.FromMilliseconds(settings.LyricsFadeMs / 2d);

        var fadeOut = new DoubleAnimation(0d, half)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
        };

        fadeOut.Completed += (_, _) =>
        {
            if (swap != _lyricSwap) return;
            _lyricFadingOut = false;

            SetLyricText(_pendingLyric, _pendingLyricIndex);

            LyricsSwap.BeginAnimation(OpacityProperty, new DoubleAnimation(0d, 1d, half)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            });
        };

        LyricsSwap.BeginAnimation(OpacityProperty, fadeOut);
    }

    /// <summary>
    /// Swaps the line with the old one fading out over the new one fading in, at the
    /// same time. The old line is frozen into the ghost layer as it looked, fully sung.
    /// </summary>
    /// <remarks>
    /// A change arriving mid-crossfade simply starts a new one from where things are:
    /// the ghost takes whatever is on screen now, so lines never pile up.
    /// </remarks>
    private void Crossfade(string line, int index, TimeSpan duration, LyricsFadeStyle style)
    {
        _lyricSwap++;
        _lyricFadingOut = false;

        double shown = LyricsSwap.Opacity;
        LyricTransitions.Reset(LyricsSwap, shown);

        CopyToGhost(LyricsText, GhostText, _shownLyric);
        CopyToGhost(LyricsHalo, GhostHalo, _shownLyric);
        GhostText.Foreground = new SolidColorBrush(LyricsTypography.TextColor(_settings.Current.LyricsStyle));

        // Start the ghost at whatever the line was showing at, so cutting into a
        // crossfade already under way does not flash.
        double from = shown;
        LyricTransitions.Reset(LyricsGhost, from);

        if (style == LyricsFadeStyle.Slide)
        {
            SetLyricText(line, index);

            double distance = Math.Max(6d, LyricsText.LineHeight * 0.6d);
            LyricTransitions.Slide(LyricsSwap, LyricsGhost, distance, duration);
            return;
        }

        LyricsGhost.BeginAnimation(OpacityProperty, new DoubleAnimation(from, 0d, duration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        });

        SetLyricText(line, index);

        LyricsSwap.BeginAnimation(OpacityProperty, new DoubleAnimation(0d, 1d, duration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
        });
    }

    /// <summary>Freezes a text block's look and text into its ghost copy.</summary>
    private static void CopyToGhost(TextBlock source, TextBlock ghost, string text)
    {
        ghost.Text = text;
        ghost.FontFamily = source.FontFamily;
        ghost.FontSize = source.FontSize;
        ghost.FontWeight = source.FontWeight;
        ghost.FontStyle = source.FontStyle;
        ghost.LineHeight = source.LineHeight;
        ghost.TextWrapping = source.TextWrapping;
        ghost.TextTrimming = source.TextTrimming;
        ghost.MaxHeight = source.MaxHeight;
        ghost.MaxWidth = source.MaxWidth;
        ghost.HorizontalAlignment = source.HorizontalAlignment;
        ghost.Foreground = source.Foreground;
        ghost.Effect = source.Effect;
        ghost.Visibility = source.Visibility;
    }

    private void SetLyricText(string line, int index)
    {
        DebugLog.Write($"lyric: line {index} ({line.Length} chars)");
        _shownLyric = line;
        BuildLyricRuns(line, index);
        LyricsHalo.Text = line;

        // Sized per line: with shrink-to-fit a long line gets smaller and a short one
        // goes back up. This also lays the text out and refreshes the fades and bars.
        ApplyLyricSize();
        UpdateWordSweep();
    }

    /// <summary>
    /// Applies the inline lyric appearance.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Everything except the surface: the widget paints no background at all, so the
    /// taskbar's own material shows through — the single decision the whole widget is
    /// built around. A lyric drawn here inherits that rather than overriding it.
    /// </para>
    /// <para>
    /// The effect goes on the halo copy underneath, never on the text. A blur applied
    /// to the live text is not a glow: it is the same glyphs, out of focus. What reads
    /// as a glow is a sharp line sitting on a blurred copy of itself.
    /// </para>
    /// </remarks>
    private void ApplyLyricAppearance()
    {
        var appearance = _settings.Current.LyricsStyle;

        LyricsTypography.ApplyFont(LyricsText, appearance);
        LyricsTypography.ApplyFont(LyricsHalo, appearance);

        LyricsText.Foreground = new SolidColorBrush(LyricsTypography.TextColor(appearance));

        var effect = LyricsTypography.BuildEffect(appearance);

        LyricsHalo.Effect = effect;
        LyricsHalo.Visibility = effect is null ? Visibility.Collapsed : Visibility.Visible;

        if (effect is not null)
            LyricsHalo.Foreground = new SolidColorBrush(LyricsTypography.EffectColor(appearance));

        // Word colors and the word/phrase choice live in the runs, so the line on
        // screen is rebuilt in place — without a fade, since it has not changed. One
        // still fading out picks the new look up when it lands.
        if (!_lyricFadingOut)
            SetLyricText(_shownLyric, _lyricIndex);
    }

    private void ApplyBarColor() => _barColor.Update(_track?.AlbumArt);

    /// <summary>
    /// Keeps the bar count and the band count in step. The analyzer is set first, so
    /// a newly added bar is fed real audio on the frame it appears rather than
    /// climbing up from zero.
    /// </summary>
    private void ApplyBarCount()
    {
        Bars.BarWidth = _settings.Current.VisualizerBarWidth;
        Bars.BarGap = _settings.Current.VisualizerBarSpacing;
        _analyzer.Contrast = _settings.Current.VisualizerContrast / 10d;

        int count = MatchesText ? TextMatchedBarCount() : _settings.Current.VisualizerBarCount;

        _analyzer.BandCount = count;
        Bars.BarCount = count;

        // A different row length moves where the bars sit in every placement.
        ApplyVisualizerPlacement();
        Bars.MaxBarHeight = _settings.Current.VisualizerHeight;
        Bars.CornerRoundness = _settings.Current.VisualizerCornerRadius / 100d;
        Bars.ShowPeaks = _settings.Current.VisualizerPeaks;

        // Eased rather than set, so dragging the slider fades rather than flickers.
        if (!_hovered) Fade(Bars, BarsOpacity);

        // A different count is a different row width, which in follow mode changes
        // how much room the text has.
        ApplyTextWidth(animate: false);
    }

    // ---- Bars that match the text ------------------------------------------

    private bool MatchesText => BarsBehind && _settings.Current.VisualizerMatchText;

    /// <summary>
    /// How many bars reach from where the row starts to the end of the text on screen,
    /// plus one past it, capped at the bar count setting.
    /// </summary>
    /// <remarks>
    /// Measured from the widget's left edge, where a row behind it starts when anchored
    /// left, across the cover and the text to the end of whichever is showing: the lyric,
    /// or the longer of the title and artist.
    /// </remarks>
    private int TextMatchedBarCount()
    {
        double text = _lyricShown == true
            ? MeasureLyricWidth()
            : Math.Max(MeasureTextWidth(TitleText), MeasureTextWidth(ArtistText));

        double span = RootMarginLeft + ArtWidth + TextMarginLeft + Math.Min(text, _textWidth);

        double gap = Bars.BarGap;
        double pitch = Math.Max(0.5d, Bars.BarWidth + gap);

        int count = (int)Math.Ceiling((span + gap) / pitch) + 1;

        return Math.Clamp(count, WidgetSettings.MinBarCount, _settings.Current.VisualizerBarCount);
    }

    /// <summary>Re-counts the bars when the text they match has changed.</summary>
    private void UpdateTextMatchedBars()
    {
        if (!MatchesText) return;

        int count = TextMatchedBarCount();
        if (count == Bars.BarCount) return;

        // The analyzer first, so new bars are fed real audio on the frame they appear,
        // and the spectrum is re-spread so the shorter or longer row still runs from
        // bass to treble.
        _analyzer.BandCount = count;
        Bars.BarCount = count;
        DebugLog.Write($"bars: matched text, now {count}");
    }

    // ---- Placement ---------------------------------------------------------

    private void Apply(TaskbarState state)
    {
        if (_hwnd == IntPtr.Zero) return;

        bool hasContent = _track?.HasContent == true;

        if (!state.IsAvailable || !state.ShouldShow || !hasContent)
        {
            // Deferred — a transient unavailable state should not blink the widget.
            if (!_hideDebounce.IsEnabled) _hideDebounce.Start();
            return;
        }

        // Showing is immediate; cancel any pending hide.
        _hideDebounce.Stop();

        EnsureTaskbarOwnership();

        double scale = state.Dpi / 96d;

        int width = (int)Math.Round(WidgetLogicalWidth * scale);
        int height = state.Rect.Height;

        // Which end of the taskbar is free is the state's business, not the widget's.
        int x = state.WidgetLeft(width) + (int)Math.Round(LeftInsetLogical * scale);
        int y = state.Rect.Top;

        bool atRightEnd = x + (width / 2) > state.Rect.Left + (state.Rect.Width / 2);
        if (atRightEnd != _atRightEnd)
        {
            _atRightEnd = atRightEnd;
            ApplyBackground();
        }

        // Only a move along a taskbar that has not otherwise changed is worth animating,
        // which is exactly the two things that move the widget while somebody is looking
        // at it: the tray changing width, and the taskbar's alignment changing. Anything
        // that moved the taskbar itself has to be matched at once instead. The widget is
        // a satellite, and a satellite that eased into position would trail its taskbar
        // through an auto-hide, a resolution change or a jump to another display.
        if (_onScreen && x != _placedX && state.Rect.Equals(_placedAgainst))
        {
            _slide.Run(_hwnd, x, y);
        }
        else
        {
            _slide.Stop();

            // Position in physical pixels and re-assert topmost in the same call.
            // Re-asserting on every taskbar change keeps the widget above other
            // topmost windows; ownership (below) keeps it above the taskbar itself.
            SetWindowPos(_hwnd, HWND_TOPMOST, x, y, width, height,
                SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        _placedAgainst = state.Rect;
        _placedX = x;
        _onScreen = true;
    }

    /// <summary>
    /// Re-applies the current placement, on a timer. See <see cref="_reassert"/>.
    /// </summary>
    /// <remarks>
    /// Deliberately only the showing case. The hide path is debounced precisely so a
    /// transient state cannot blink the widget, and a timer that could reach it would
    /// re-arm that debounce once a second forever.
    /// </remarks>
    /// <remarks>
    /// <para>
    /// Deliberately not <see cref="Apply"/>. Recovering from Show Desktop needs the
    /// window put back into the composition and nothing else: a <c>SetWindowPos</c>
    /// carrying <c>SWP_NOMOVE | SWP_NOSIZE</c> was measured bringing the widget
    /// straight back while the desktop was still showing. Going through the full
    /// placement instead moved, resized and re-inserted the window on every tick, which
    /// on a layered window is a whole composition pass to achieve what an empty one
    /// achieves.
    /// </para>
    /// <para>
    /// That surplus work is what made a shorter interval flicker: clicking a taskbar
    /// item raises the taskbar and the widget rides up with it as its owned window, and
    /// a full reposition landing inside that reorder is visible. Asking for nothing but
    /// the z-order gives the collision far less to collide with.
    /// </para>
    /// <para>
    /// Geometry is not this timer's business. It arrives through the tracker, which is
    /// the path that owns it and the only one that knows when it changed.
    /// </para>
    /// </remarks>
    private void Reassert()
    {
        if (_hwnd == IntPtr.Zero) return;

        // Our own menu is the one topmost window the widget should not climb over.
        if (_flyoutOpen?.Invoke() == true) return;

        var state = _tracker.Current;
        if (!state.IsAvailable || !state.ShouldShow || _track?.HasContent != true) return;

        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    /// <summary>
    /// Gives the widget a way to tell when the app's own flyout is up, which is the
    /// one thing it stands aside for. See <see cref="_flyoutOpen"/>.
    /// </summary>
    public void YieldTo(Func<bool> flyoutOpen) => _flyoutOpen = flyoutOpen;

    /// <summary>
    /// Makes the taskbar the widget's owner window.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Re-asserting <c>HWND_TOPMOST</c> is not enough on its own. Clicking the
    /// taskbar — an icon or empty space — raises <c>Shell_TrayWnd</c> within the
    /// topmost band and fires no foreground or location event, so there is nothing
    /// to react to and the widget ends up behind the taskbar.
    /// </para>
    /// <para>
    /// The window manager guarantees an owned window stays above its owner in
    /// z-order. Owning the widget to the taskbar makes it ride up automatically
    /// whenever the taskbar raises itself, with no event handling at all.
    /// </para>
    /// <para>
    /// The handle changes when Explorer restarts, so this re-owns to the current
    /// one. A cross-process owner cannot destroy our window (that only happens
    /// within the owner's own thread), so a stale handle briefly during a restart
    /// is harmless.
    /// </para>
    /// </remarks>
    private void EnsureTaskbarOwnership()
    {
        IntPtr taskbar = _tracker.TaskbarHandle;
        if (taskbar == IntPtr.Zero || taskbar == _ownerHandle) return;

        SetWindowLongPtr(_hwnd, GWLP_HWNDPARENT, taskbar);
        _ownerHandle = taskbar;
        DebugLog.Write($"owner set to taskbar 0x{taskbar:X}");
    }

    private void HideNow()
    {
        // The panel goes when the widget goes. A lyric floating over the desktop with
        // nothing on the taskbar under it reads as a stuck window, and the panel's own
        // grace period cannot tell a closed source from the gap between two songs —
        // whereas the debounce that leads here already has.
        _panel?.HideNow();

        if (_hwnd == IntPtr.Zero) return;

        _slide.Stop();
        _onScreen = false;

        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_HIDEWINDOW);
    }
}
