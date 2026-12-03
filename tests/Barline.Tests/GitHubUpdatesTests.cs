using System.IO;
using Barline.Platform;
using Xunit;

namespace Barline.Tests;

/// <summary>Updating a folder copy from the fork's GitHub releases.</summary>
public class GitHubUpdatesTests
{
    [Theory]
    [InlineData("2.5.1", "2.5.0", true)]
    [InlineData("2.6.0", "2.5.9", true)]
    [InlineData("2.5.0", "2.5.0", false)]
    [InlineData("2.4.9", "2.5.0", false)]
    [InlineData("2.5", "2.5.0", false)]
    [InlineData("3.0", "2.9.9", true)]
    [InlineData("not a version", "2.5.0", false)]
    public void Only_a_newer_version_is_an_update(string candidate, string current, bool newer) =>
        Assert.Equal(newer, GitHubUpdates.IsNewer(candidate, current));

    private const string Release = """
        {
          "tag_name": "v2.5.1",
          "draft": false,
          "prerelease": false,
          "assets": [
            { "name": "Barline-improved-v2.5.1-win-x64.zip.sha256", "browser_download_url": "https://example.test/zip.sha256" },
            { "name": "Barline-improved-v2.5.1-win-x64.zip", "browser_download_url": "https://example.test/zip" }
          ]
        }
        """;

    [Fact]
    public void A_release_gives_its_version_zip_and_checksum()
    {
        var release = GitHubUpdates.Parse(Release);

        Assert.NotNull(release);
        Assert.Equal("2.5.1", release.Version);
        Assert.Equal("https://example.test/zip", release.ZipUrl);
        Assert.Equal("https://example.test/zip.sha256", release.ChecksumUrl);
    }

    [Fact]
    public void Drafts_prereleases_and_releases_without_the_app_are_skipped()
    {
        Assert.Null(GitHubUpdates.Parse(Release.Replace("\"draft\": false", "\"draft\": true")));
        Assert.Null(GitHubUpdates.Parse(Release.Replace("\"prerelease\": false", "\"prerelease\": true")));
        Assert.Null(GitHubUpdates.Parse("""{ "tag_name": "v2.5.1", "assets": [] }"""));
    }

    [Fact]
    public void Swap_replaces_files_and_keeps_the_old_ones_aside()
    {
        string root = Path.Combine(Path.GetTempPath(), "barline-swap-" + Guid.NewGuid().ToString("N"));
        string staged = Path.Combine(root, "staged");
        string install = Path.Combine(root, "install");
        Directory.CreateDirectory(staged);
        Directory.CreateDirectory(install);

        try
        {
            File.WriteAllText(Path.Combine(install, "Barline.exe"), "old");
            File.WriteAllText(Path.Combine(install, "mine.txt"), "untouched");
            File.WriteAllText(Path.Combine(staged, "Barline.exe"), "new");
            File.WriteAllText(Path.Combine(staged, "added.dll"), "added");

            GitHubUpdates.Swap(staged, install);

            Assert.Equal("new", File.ReadAllText(Path.Combine(install, "Barline.exe")));
            Assert.Equal("added", File.ReadAllText(Path.Combine(install, "added.dll")));
            Assert.Equal("untouched", File.ReadAllText(Path.Combine(install, "mine.txt")));

            var aside = Directory.GetFiles(install).Select(Path.GetFileName).Where(n => GitHubUpdates.IsSetAside(n!)).ToList();
            Assert.Single(aside);
            Assert.StartsWith("Barline.exe.", aside[0]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("Barline.exe.1a2b3c4d.old", true)]
    [InlineData("wpfgfx_cor3.dll.0123abcd.old", true)]
    [InlineData("notes.old", false)]
    [InlineData("backup.txt.old", false)]
    [InlineData("Barline.exe", false)]
    public void Only_files_an_update_set_aside_are_cleaned_up(string name, bool setAside) =>
        Assert.Equal(setAside, GitHubUpdates.IsSetAside(name));
}
