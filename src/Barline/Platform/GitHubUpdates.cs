using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Barline.Diagnostics;

namespace Barline.Platform;

/// <summary>A release on GitHub that can be installed over this copy.</summary>
/// <param name="Version">Three-part version, without the leading v.</param>
/// <param name="ZipUrl">The app zip, as the release workflow names it.</param>
/// <param name="ChecksumUrl">The SHA-256 file beside it, or null if the release has none.</param>
internal sealed record GitHubRelease(string Version, string ZipUrl, string? ChecksumUrl);

/// <summary>
/// Updates a portable copy of Barline from the fork's GitHub releases.
/// </summary>
/// <remarks>
/// <para>
/// A copy run from a folder has no Store to update it, so it asks GitHub for the latest
/// release, and when that is newer, downloads the zip the release workflow attached,
/// checks it against the checksum published beside it, and swaps the files in place.
/// </para>
/// <para>
/// The swap works on a running copy because Windows lets a file that is in use be
/// renamed, just not overwritten or deleted. Each file about to be replaced is renamed
/// to <c>*.old</c>, the new one is copied to its name, and the app restarts into it.
/// The old files are deleted on the next start, once nothing has them open.
/// </para>
/// </remarks>
internal static class GitHubUpdates
{
    private const string LatestReleaseUrl =
        "https://api.github.com/repos/Pedro-Brito-09/Barline-improved/releases/latest";

    /// <summary>What the left-behind files of an update are called.</summary>
    private const string OldSuffix = ".old";

    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Barline-improved/{AppInfo.Version}");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    });

    /// <summary>The folder this copy runs from, which is what an update replaces.</summary>
    private static string InstallFolder => AppContext.BaseDirectory;

    /// <summary>The latest release, when it is newer than this copy; otherwise null.</summary>
    public static async Task<GitHubRelease?> CheckAsync()
    {
        string json = await Http.Value.GetStringAsync(LatestReleaseUrl);
        var release = Parse(json);

        if (release is null)
        {
            DebugLog.Write("updates: the latest release has no app zip");
            return null;
        }

        DebugLog.Write($"updates: latest on GitHub is {release.Version}, running {AppInfo.Version}");
        return IsNewer(release.Version, AppInfo.Version) ? release : null;
    }

    /// <summary>Reads a release from the GitHub API's JSON; null if it has no app zip or is a draft.</summary>
    internal static GitHubRelease? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) return null;
        if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True) return null;
        if (!root.TryGetProperty("tag_name", out var tag) || tag.GetString() is not { } tagName) return null;

        string? zip = null, checksum = null;

        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                string name = asset.GetProperty("name").GetString() ?? string.Empty;
                string url = asset.GetProperty("browser_download_url").GetString() ?? string.Empty;

                if (name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase)) zip = url;
                else if (name.EndsWith("-win-x64.zip.sha256", StringComparison.OrdinalIgnoreCase)) checksum = url;
            }
        }

        return zip is null ? null : new GitHubRelease(tagName.TrimStart('v', 'V'), zip, checksum);
    }

    /// <summary>Whether a release's version is newer than the one running.</summary>
    internal static bool IsNewer(string candidate, string current) =>
        System.Version.TryParse(Pad(candidate), out var a) &&
        System.Version.TryParse(Pad(current), out var b) &&
        a > b;

    private static string Pad(string version)
    {
        // "2.5" and "2.5.0" are the same release; Version would call the first older.
        string core = version.Split('-', '+')[0];
        int parts = core.Split('.').Length;
        return parts >= 3 ? core : core + string.Concat(Enumerable.Repeat(".0", 3 - parts));
    }

    /// <summary>
    /// Downloads, checks and puts a release in place. The caller restarts the app.
    /// </summary>
    /// <returns>An error to show, or null once the new files are in place.</returns>
    public static async Task<string?> InstallAsync(GitHubRelease release, IProgress<UpdateProgress>? progress)
    {
        string work = Path.Combine(Path.GetTempPath(), "Barline-update", release.Version);

        try
        {
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            Directory.CreateDirectory(work);

            string zip = Path.Combine(work, "update.zip");
            await DownloadAsync(release.ZipUrl, zip, progress);

            if (release.ChecksumUrl is { } checksumUrl)
            {
                string expected = (await Http.Value.GetStringAsync(checksumUrl)).Split(' ', '\t', '\n')[0].Trim();
                string actual = await HashAsync(zip);

                if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                {
                    DebugLog.Write($"updates: checksum mismatch, expected {expected}, got {actual}");
                    return "The download did not match its checksum, so nothing was installed.";
                }
            }

            progress?.Report(new UpdateProgress(0d, true));

            string staged = Path.Combine(work, "files");
            ZipFile.ExtractToDirectory(zip, staged);

            if (!File.Exists(Path.Combine(staged, "Barline.exe")))
                return "The download did not contain Barline, so nothing was installed.";

            Swap(staged, InstallFolder);
            progress?.Report(new UpdateProgress(1d, true));

            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            DebugLog.Write($"updates: no write access: {ex.Message}");
            return "Barline's folder cannot be written to. Move it somewhere you own, such as Documents.";
        }
        catch (Exception ex)
        {
            DebugLog.Write($"updates: install failed: {ex.Message}");
            return "The update could not be installed just now. Try again later.";
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); } catch { /* temp */ }
        }
    }

    private static async Task DownloadAsync(string url, string path, IProgress<UpdateProgress>? progress)
    {
        using var response = await Http.Value.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        long? total = response.Content.Headers.ContentLength;
        await using var source = await response.Content.ReadAsStreamAsync();
        await using var target = File.Create(path);

        var buffer = new byte[81920];
        long done = 0;
        int read;

        while ((read = await source.ReadAsync(buffer)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read));
            done += read;

            if (total is > 0) progress?.Report(new UpdateProgress(done / (double)total.Value, false));
        }
    }

    private static async Task<string> HashAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
    }

    /// <summary>
    /// Puts every staged file in place, moving each one it replaces aside first. If any
    /// step fails, what was moved aside is put back, so a failed update leaves the copy
    /// that was running untouched.
    /// </summary>
    internal static void Swap(string staged, string install)
    {
        var moved = new List<(string Target, string Aside)>();
        var added = new List<string>();

        try
        {
            foreach (string file in Directory.EnumerateFiles(staged, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(install, Path.GetRelativePath(staged, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);

                if (File.Exists(target))
                {
                    string aside = target + "." + Guid.NewGuid().ToString("N")[..8] + OldSuffix;
                    File.Move(target, aside);
                    moved.Add((target, aside));
                }

                File.Copy(file, target);
                added.Add(target);
            }
        }
        catch
        {
            foreach (string file in added)
                try { File.Delete(file); } catch { /* best effort */ }

            foreach (var (target, aside) in moved)
                try { File.Move(aside, target, overwrite: true); } catch { /* best effort */ }

            throw;
        }
    }

    /// <summary>Whether a file name is one <see cref="Swap"/> gave a replaced file.</summary>
    internal static bool IsSetAside(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name, @"^.+\.[0-9a-f]{8}\.old$");

    /// <summary>
    /// Deletes what an earlier update moved aside. Run at startup, once the copy that
    /// had them open has exited; anything still held is left for next time.
    /// </summary>
    public static void CleanUp()
    {
        try
        {
            // Only names this class made: the original name, eight hex digits, .old. A
            // copy kept in a shared folder must never take somebody's own .old files.
            foreach (string file in Directory.EnumerateFiles(InstallFolder, "*" + OldSuffix, SearchOption.AllDirectories))
            {
                if (!IsSetAside(Path.GetFileName(file))) continue;
                try { File.Delete(file); } catch { /* still in use */ }
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write($"updates: could not clean up: {ex.Message}");
        }
    }
}
