using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Barline.Diagnostics;
using static Barline.Shell.NativeMethods;

namespace Barline.Media;

/// <summary>
/// Watches the player's own window title, which names the track the moment it changes.
/// </summary>
/// <remarks>
/// <para>
/// Spotify's window title is "Artist - Title" while a track plays, and it changes the
/// instant the track does. The media session it publishes to Windows carries the same
/// title 2 to 9 seconds later, and sometimes not at all when tracks are skipped quickly.
/// So for Spotify the title is taken from here first, and the session fills in the
/// rest (album, cover, controls) when it catches up.
/// </para>
/// <para>
/// Event-driven, not polled: a WinEvent hook on Spotify's processes is told whenever
/// one of their windows is renamed. Set on the UI thread, out of context, so the
/// callback arrives on the UI thread through its message loop.
/// </para>
/// </remarks>
internal sealed class PlayerWindowTitle : IDisposable
{
    private const uint EVENT_OBJECT_NAMECHANGE = 0x800C;
    private const int OBJID_WINDOW = 0;

    private readonly Dispatcher _dispatcher;
    private readonly WinEventProc _callback;
    private readonly List<IntPtr> _hooks = [];
    private string? _watching;
    private string _last = string.Empty;

    public PlayerWindowTitle(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;

        // Kept in a field: the hook holds only a native pointer to it, and a delegate
        // collected while hooked crashes the process on the next window rename.
        _callback = OnNameChange;
    }

    /// <summary>Raised on the UI thread with the artist and title the window now shows.</summary>
    public event Action<string, string>? TrackNamed;

    /// <summary>Starts watching the player behind a media session, or stops if it has no title to watch.</summary>
    public void Watch(string? sourceAppId)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => Watch(sourceAppId));
            return;
        }

        // Hooked afresh every time, even for the same player: a player restarted since
        // has new processes, and the old hooks are on ones that are gone.
        string? process = ProcessFor(sourceAppId);
        Unhook();
        _watching = process;
        _last = string.Empty;
        if (process is null) return;

        foreach (var p in Process.GetProcessesByName(process))
        {
            using (p)
            {
                var hook = SetWinEventHook(
                    EVENT_OBJECT_NAMECHANGE, EVENT_OBJECT_NAMECHANGE, IntPtr.Zero,
                    _callback, (uint)p.Id, 0, WINEVENT_OUTOFCONTEXT);

                if (hook != IntPtr.Zero) _hooks.Add(hook);
            }
        }

        DebugLog.Write($"player title: watching {process} ({_hooks.Count} processes)");
    }

    /// <summary>The process whose window names the track, for players known to do that.</summary>
    private static string? ProcessFor(string? sourceAppId) =>
        sourceAppId?.Contains("Spotify", StringComparison.OrdinalIgnoreCase) == true ? "Spotify" : null;

    private void OnNameChange(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != OBJID_WINDOW || idChild != 0 || hwnd == IntPtr.Zero) return;

        string text = WindowText(hwnd);
        if (text.Length == 0 || text == _last) return;

        if (Parse(text) is not { } named) return;

        _last = text;
        DebugLog.Write($"player title: '{text}'");
        TrackNamed?.Invoke(named.Artist, named.Title);
    }

    /// <summary>
    /// Splits "Artist - Title". Anything else (Spotify paused shows its own name) is not
    /// a track and gives null.
    /// </summary>
    internal static (string Artist, string Title)? Parse(string text)
    {
        int split = text.IndexOf(" - ", StringComparison.Ordinal);
        if (split <= 0 || split + 3 >= text.Length) return null;

        string artist = text[..split].Trim();
        string title = text[(split + 3)..].Trim();
        return artist.Length == 0 || title.Length == 0 ? null : (artist, title);
    }

    private static string WindowText(IntPtr hwnd)
    {
        var buffer = new StringBuilder(512);
        return GetWindowText(hwnd, buffer, buffer.Capacity) > 0 ? buffer.ToString() : string.Empty;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    private void Unhook()
    {
        foreach (var hook in _hooks) UnhookWinEvent(hook);
        _hooks.Clear();
    }

    public void Dispose()
    {
        if (_dispatcher.CheckAccess()) Unhook();
        else _dispatcher.Invoke(Unhook);
    }
}
