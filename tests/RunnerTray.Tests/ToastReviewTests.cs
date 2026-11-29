using Xunit;

namespace RunnerTray.Tests;

/// <summary>Round 2 review fixes: clicks before the app is ready, mutes while Settings is open, saving a broken file, combined balloons.</summary>
public class ToastReviewTests
{
    [Fact]
    public void Clicks_before_the_handler_wait_and_come_in_order()
    {
        var inbox = new ClickInbox<string>();
        var seen = new List<string>();
        inbox.Post("first");
        inbox.Post("second");
        Assert.Equal(2, inbox.Waiting);

        inbox.SetHandler(seen.Add);
        Assert.Equal(new[] { "first", "second" }, seen);
        Assert.Equal(0, inbox.Waiting);

        inbox.Post("third"); // with a handler: at once
        Assert.Equal(new[] { "first", "second", "third" }, seen);
    }

    [Fact]
    public void Only_the_newest_clicks_wait()
    {
        var inbox = new ClickInbox<int>();
        for (var i = 0; i < ClickInbox<int>.MaxWaiting + 5; i++) inbox.Post(i);
        var seen = new List<int>();
        inbox.SetHandler(seen.Add);
        Assert.Equal(Enumerable.Range(5, ClickInbox<int>.MaxWaiting), seen);
    }

    [Fact]
    public void A_mute_from_a_toast_survives_saving_Settings()
    {
        var atOpen = new List<string> { "web", "api/Lint" };
        var current = new List<string> { "web", "api/Lint", "acme/api/CI" }; // muted from a toast while Settings was open
        var edited = new AppConfig { MutedWorkflows = new() { "api/Lint", "docs" } }; // the user removed "web" and added "docs"

        Assert.Equal(1, NotificationPolicy.KeepNewMutes(atOpen, current, edited));
        Assert.Equal(new[] { "api/Lint", "docs", "acme/api/CI" }, edited.MutedWorkflows);
    }

    [Fact]
    public void A_mute_the_user_also_typed_is_not_added_twice()
    {
        var edited = new AppConfig { MutedWorkflows = new() { "ACME/api/CI" } };
        Assert.Equal(0, NotificationPolicy.KeepNewMutes(Array.Empty<string>(), new[] { "acme/api/CI" }, edited));
        Assert.Single(edited.MutedWorkflows);
    }

    [Fact]
    public void Try_save_does_not_overwrite_a_broken_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{ broken");
            var config = AppConfig.Load(path);
            Assert.NotNull(config.LoadError);
            config.MutedWorkflows.Add("api");

            Assert.False(config.TrySave(path));
            Assert.Equal("{ broken", File.ReadAllText(path));

            var good = new AppConfig();
            Assert.True(good.TrySave(path));
            Assert.Null(AppConfig.Load(path).LoadError);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Two_balloons_of_one_refresh_keep_the_first_page()
    {
        var run = new NotificationMessage("api failed", "CI on main, by jlee", true, "https://github.com/acme/api/actions/runs/1") { MutePattern = "acme/api/CI" };
        var alert = new NotificationMessage("Runner offline", "mac-mini-01 is offline for 6 minutes.", false, "https://github.com/organizations/acme/settings/actions/runners");

        var combined = NotificationPolicy.Combine(run, alert);

        Assert.Equal("api failed", combined.Title);
        Assert.Equal(run.Url, combined.Url);
        Assert.True(combined.IsError);
        Assert.Contains("CI on main, by jlee", combined.Text, StringComparison.Ordinal);
        Assert.Contains("Runner offline: mac-mini-01", combined.Text, StringComparison.Ordinal);
        Assert.Equal(run.Url, NotificationPolicy.Combine(alert with { Url = null }, run).Url); // no page in the first: the second's
    }

    [Fact]
    public void A_combined_balloon_fits_the_balloon_limit()
    {
        var a = new NotificationMessage("A", new string('a', 200), false, null);
        var b = new NotificationMessage("B", new string('b', 200), false, null);
        var combined = NotificationPolicy.Combine(a, b);
        Assert.Equal(NotificationPolicy.BalloonTextMax, combined.Text.Length);
        Assert.EndsWith("…", combined.Text, StringComparison.Ordinal);
    }
}
