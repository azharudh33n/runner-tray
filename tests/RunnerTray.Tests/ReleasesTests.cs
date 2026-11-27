using Xunit;

namespace RunnerTray.Tests;

public class UpdateChannelTests
{
    [Theory]
    [InlineData(null, "stable")]
    [InlineData("", "stable")]
    [InlineData("stable", "stable")]
    [InlineData("beta", "beta")]
    [InlineData(" Beta ", "beta")]
    [InlineData("nightly", "stable")]
    public void Unknown_channels_are_stable(string? written, string expected) =>
        Assert.Equal(expected, UpdateChannels.Normalize(written));

    [Fact]
    public void Only_beta_accepts_prereleases()
    {
        Assert.True(UpdateChannels.AllowsPrerelease("beta"));
        Assert.False(UpdateChannels.AllowsPrerelease("stable"));
        Assert.False(UpdateChannels.AllowsPrerelease(null));
    }

    [Fact]
    public void Config_keeps_a_safe_channel()
    {
        var config = new AppConfig { UpdateChannel = "BETA" };
        config.Normalize();
        Assert.Equal("beta", config.UpdateChannel);

        config.UpdateChannel = "something";
        config.Normalize();
        Assert.Equal("stable", config.UpdateChannel);

        Assert.Equal("stable", new AppConfig().UpdateChannel);
    }

    [Fact]
    public void Release_page_uses_the_tag() =>
        Assert.Equal("https://github.com/azharudh33n/runner-tray/releases/tag/v1.1.0", Releases.PageUrl("1.1.0"));
}

public class ReleaseVersionTests
{
    [Theory]
    [InlineData("1.1.0", "1.0.0")]
    [InlineData("1.0.10", "1.0.9")]
    [InlineData("2.0.0", "1.9.9")]
    [InlineData("1.1.0", "1.1.0-beta.2")]
    [InlineData("1.1.0-beta.2", "1.1.0-beta.1")]
    [InlineData("1.1.0-beta.10", "1.1.0-beta.9")]
    [InlineData("1.1.0-beta", "1.1.0-alpha")]
    [InlineData("1.1.0-beta.1", "1.1.0-beta")]
    [InlineData("1.1.0-rc.1", "1.1.0-beta.5")]
    [InlineData("1.1.0-beta.1", "1.0.9")]
    [InlineData("v1.2.0", "1.1.9")]
    [InlineData("1.0.1", "1.0")]
    public void Later_versions_are_newer(string later, string earlier)
    {
        Assert.True(ReleaseVersion.IsNewer(later, earlier));
        Assert.False(ReleaseVersion.IsNewer(earlier, later));
    }

    [Theory]
    [InlineData("1.1.0", "1.1.0")]
    [InlineData("1.1.0+abc123", "1.1.0")]
    [InlineData("v1.1.0", "1.1.0")]
    [InlineData("1.1", "1.1.0")]
    public void Same_versions_are_not_newer(string a, string b)
    {
        Assert.False(ReleaseVersion.IsNewer(a, b));
        Assert.False(ReleaseVersion.IsNewer(b, a));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1.x.0")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0-beta..1")]
    [InlineData("1.2.3.4.5")]
    [InlineData("-1.0.0")]
    public void Unreadable_versions_are_never_newer(string text)
    {
        Assert.Null(ReleaseVersion.Clean(text));
        Assert.False(ReleaseVersion.IsNewer(text, "0.0.1"));
        Assert.False(ReleaseVersion.IsNewer("9.9.9", text));
    }

    [Theory]
    [InlineData("1.1.0+abc123", "1.1.0")]
    [InlineData("v1.2.0-beta.1", "1.2.0-beta.1")]
    [InlineData(" 1.0.0 ", "1.0.0")]
    public void Clean_drops_v_and_build_metadata(string text, string expected) =>
        Assert.Equal(expected, ReleaseVersion.Clean(text));
}

public sealed class WhatsNewTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"RunnerTray-Tests-{Guid.NewGuid():N}");

    private string FilePath => Path.Combine(_dir, "last-version.txt");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("1.0.0", "1.1.0", false, true)]
    [InlineData("1.1.0-beta.1", "1.1.0", false, true)]
    [InlineData("1.1.0", "1.1.0", true, false)]
    [InlineData("1.2.0", "1.1.0", true, false)]
    [InlineData(null, "1.1.0", false, false)]
    [InlineData("", "1.1.0", false, false)]
    [InlineData(null, "1.1.0", true, true)]
    [InlineData("garbage", "1.1.0", true, false)]
    public void Shows_only_after_an_update(string? lastRun, string current, bool ranBefore, bool expected) =>
        Assert.Equal(expected, WhatsNewNotice.ShouldShow(lastRun, current, ranBefore));

    [Fact]
    public void First_install_says_nothing_and_remembers_the_version()
    {
        Assert.Null(WhatsNewNotice.Check("1.1.0", ranBefore: false, FilePath));
        Assert.Equal("1.1.0", File.ReadAllText(FilePath));
    }

    [Fact]
    public void Update_is_announced_once()
    {
        Assert.Null(WhatsNewNotice.Check("1.1.0", ranBefore: false, FilePath));
        Assert.Equal("1.2.0", WhatsNewNotice.Check("1.2.0+abc", ranBefore: true, FilePath));
        Assert.Null(WhatsNewNotice.Check("1.2.0", ranBefore: true, FilePath));
        Assert.Equal("1.2.0", File.ReadAllText(FilePath));
    }

    [Fact]
    public void Update_from_a_version_without_the_record_is_announced() =>
        Assert.Equal("1.1.0", WhatsNewNotice.Check("1.1.0", ranBefore: true, FilePath));

    [Fact]
    public void Going_back_to_an_older_version_says_nothing()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "1.2.0");
        Assert.Null(WhatsNewNotice.Check("1.1.0", ranBefore: true, FilePath));
        Assert.Equal("1.1.0", File.ReadAllText(FilePath));
    }

    [Fact]
    public void Unreadable_current_version_is_ignored()
    {
        Assert.Null(WhatsNewNotice.Check("dev", ranBefore: true, FilePath));
        Assert.False(File.Exists(FilePath));
    }
}
