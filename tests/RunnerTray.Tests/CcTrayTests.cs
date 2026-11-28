using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>The CCTray feed: cctray.xml and status.json from the snapshot, and the rules of the local listener.</summary>
public class CcTrayTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 14, 0, 0, TimeSpan.FromHours(1));
    private const int Port = 8452;

    private static RunInfo Run(long id, string repo, RunState state, int minutesAgo = 10, string workflow = "CI", string branch = "main", long number = 0) =>
        new(id, repo, workflow, branch, "push", "octo", state, Now.AddMinutes(-minutesAgo), Now.AddMinutes(-minutesAgo + 3), $"https://github.com/acme/{repo}/actions/runs/{id}")
        {
            Number = number,
        };

    private static Snapshot Snap(params RunInfo[] runs) =>
        new("acme", true, runs, new[] { new RunnerInfo("r1", true, true, Array.Empty<string>()), new RunnerInfo("r2", false, false, Array.Empty<string>()) }, null, Now)
        {
            DataAt = Now,
        };

    private static XElement Project(Snapshot snapshot, string name) =>
        XDocument.Parse(CcTrayWriter.Xml(CcTrayWriter.Projects(snapshot))).Root!.Elements("Project").Single(p => (string)p.Attribute("name")! == name);

    [Fact]
    public void Xml_has_one_project_per_workflow_with_the_cctray_attributes()
    {
        var snapshot = Snap(
            Run(1, "web", RunState.Success, minutesAgo: 30, number: 41),
            Run(2, "web", RunState.Failure, minutesAgo: 10, number: 42),
            Run(3, "web", RunState.Success, minutesAgo: 5, branch: "feature/x", number: 43),
            Run(4, "api", RunState.Success, minutesAgo: 20, workflow: "Build", number: 7));

        var doc = XDocument.Parse(CcTrayWriter.Xml(CcTrayWriter.Projects(snapshot)));

        Assert.Equal("Projects", doc.Root!.Name.LocalName);
        Assert.Equal(2, doc.Root.Elements("Project").Count()); // the feature branch does not stand for the workflow
        var web = Project(snapshot, "acme/web: CI");
        Assert.Equal("Sleeping", (string)web.Attribute("activity")!);
        Assert.Equal("Failure", (string)web.Attribute("lastBuildStatus")!);
        Assert.Equal("42", (string)web.Attribute("lastBuildLabel")!);
        Assert.Equal("2026-11-28T13:53:00+01:00", (string)web.Attribute("lastBuildTime")!);
        Assert.Equal("https://github.com/acme/web/actions/runs/2", (string)web.Attribute("webUrl")!);
        Assert.Equal("Success", (string)Project(snapshot, "acme/api: Build").Attribute("lastBuildStatus")!);
    }

    [Fact]
    public void A_running_workflow_is_building_and_keeps_the_last_finished_status()
    {
        var snapshot = Snap(
            Run(1, "web", RunState.Failure, minutesAgo: 30, number: 41),
            Run(2, "web", RunState.Running, minutesAgo: 2, number: 42));

        var web = Project(snapshot, "acme/web: CI");

        Assert.Equal("Building", (string)web.Attribute("activity")!);
        Assert.Equal("Failure", (string)web.Attribute("lastBuildStatus")!);
        Assert.Equal("41", (string)web.Attribute("lastBuildLabel")!);
        Assert.Equal("https://github.com/acme/web/actions/runs/2", (string)web.Attribute("webUrl")!); // the newest run
    }

    [Theory]
    [InlineData(RunState.Cancelled, "Unknown")]
    [InlineData(RunState.Other, "Unknown")]
    [InlineData(RunState.Success, "Success")]
    [InlineData(RunState.Failure, "Failure")]
    public void Status_words_are_the_ones_cctray_knows(RunState state, string expected)
    {
        Assert.Equal(expected, CcTrayWriter.Projects(Snap(Run(1, "web", state))).Single().LastBuildStatus);
    }

    [Fact]
    public void A_workflow_with_no_finished_run_is_unknown_and_building()
    {
        var project = CcTrayWriter.Projects(Snap(Run(9, "web", RunState.Queued, number: 3))).Single();

        Assert.Equal("Unknown", project.LastBuildStatus);
        Assert.Equal("Building", project.Activity);
        Assert.Equal("3", project.LastBuildLabel);
    }

    [Fact]
    public void Names_and_links_are_escaped()
    {
        var run = Run(1, "web", RunState.Success, workflow: "Build & \"test\" <fast>\u0001") with { Url = "https://github.com/a?b=1&c=2" };

        var xml = CcTrayWriter.Xml(CcTrayWriter.Projects(Snap(run)));

        Assert.Contains("&amp;", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("<fast>", xml, StringComparison.Ordinal);
        var project = XDocument.Parse(xml).Root!.Element("Project")!;
        Assert.Equal("acme/web: Build & \"test\" <fast>", (string)project.Attribute("name")!); // the control character is removed
        Assert.Equal("https://github.com/a?b=1&c=2", (string)project.Attribute("webUrl")!);
    }

    [Fact]
    public void Emoji_in_names_are_kept_so_names_stay_apart()
    {
        var rocket = Run(1, "web", RunState.Success, workflow: "\U0001F680 Deploy");
        var testTube = Run(2, "web", RunState.Success, workflow: "\U0001F9EA Deploy");

        var names = XDocument.Parse(CcTrayWriter.Xml(CcTrayWriter.Projects(Snap(rocket, testTube)))).Root!
            .Elements("Project").Select(p => (string)p.Attribute("name")!).ToList();

        Assert.Contains("acme/web: \U0001F680 Deploy", names);
        Assert.Contains("acme/web: \U0001F9EA Deploy", names);
    }

    [Fact]
    public void Half_surrogate_pairs_and_control_characters_are_removed()
    {
        Assert.Equal("ab", CcTrayWriter.Clean("a\uD83Db\u0001"));
        Assert.Equal("a\U0001F680", CcTrayWriter.Clean("a\U0001F680\uDE80"));
        Assert.Equal("tab\tline\n", CcTrayWriter.Clean("tab\tline\n"));
    }

    [Fact]
    public void Times_are_iso_8601_with_the_offset()
    {
        Assert.Equal("2026-01-02T03:04:05-05:00", CcTrayWriter.Time(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(-5))));
        Assert.Equal("2026-01-02T03:04:05+00:00", CcTrayWriter.Time(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)));
    }

    [Fact]
    public void Empty_snapshot_gives_an_empty_projects_element()
    {
        var doc = XDocument.Parse(CcTrayWriter.Xml(CcTrayWriter.Projects(Snap())));

        Assert.Equal("Projects", doc.Root!.Name.LocalName);
        Assert.Empty(doc.Root.Elements());
    }

    [Fact]
    public void Json_has_the_same_projects_with_repository_branch_and_runner_counts()
    {
        var snapshot = Snap(Run(2, "web", RunState.Failure, number: 42));

        using var doc = JsonDocument.Parse(CcTrayWriter.Json(snapshot, CcTrayWriter.Projects(snapshot)));
        var root = doc.RootElement;

        Assert.Equal(CcTrayWriter.JsonFormat, root.GetProperty("format").GetString());
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal("acme", root.GetProperty("owner").GetString());
        Assert.False(root.GetProperty("stale").GetBoolean());
        var project = root.GetProperty("projects").EnumerateArray().Single();
        Assert.Equal("acme/web: CI", project.GetProperty("name").GetString());
        Assert.Equal("web", project.GetProperty("repo").GetString());
        Assert.Equal("CI", project.GetProperty("workflow").GetString());
        Assert.Equal("main", project.GetProperty("branch").GetString());
        Assert.Equal("failed", project.GetProperty("state").GetString());
        Assert.Equal("Failure", project.GetProperty("lastBuildStatus").GetString());
        Assert.Equal("42", project.GetProperty("lastBuildLabel").GetString());
        Assert.Equal(1, root.GetProperty("runners").GetProperty("busy").GetInt32());
        Assert.Equal(0, root.GetProperty("runners").GetProperty("idle").GetInt32());
        Assert.Equal(1, root.GetProperty("runners").GetProperty("offline").GetInt32());
    }

    // ---------- the request handler ----------

    private static FeedResponse Handle(string head) =>
        FeedRoutes.Handle(FeedRoutes.Parse(head), Port, () => "<Projects />", () => "{}");

    [Fact]
    public void Get_cctray_xml_answers_with_the_feed()
    {
        var response = Handle("GET /cctray.xml HTTP/1.1\r\nHost: 127.0.0.1:8452\r\nUser-Agent: CCMenu\r\n");

        Assert.Equal(200, response.Status);
        Assert.StartsWith("application/xml", response.ContentType, StringComparison.Ordinal);
        Assert.Equal("<Projects />", response.Body);
    }

    [Fact]
    public void Get_status_json_answers_with_json_and_a_query_is_ignored()
    {
        var response = Handle("GET /status.json?t=1 HTTP/1.1\r\nHost: localhost:8452\r\n");

        Assert.Equal(200, response.Status);
        Assert.StartsWith("application/json", response.ContentType, StringComparison.Ordinal);
        Assert.Equal("{}", response.Body);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("HEAD")]
    [InlineData("OPTIONS")]
    public void Only_get_is_allowed(string method)
    {
        var response = Handle($"{method} /cctray.xml HTTP/1.1\r\nHost: 127.0.0.1:8452\r\n");

        Assert.Equal(405, response.Status);
        Assert.Contains("Allow: GET", Encoding.ASCII.GetString(FeedRoutes.Encode(response)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/cctray.xml/")]
    [InlineData("/../config.json")]
    [InlineData("/CCTRAY.XML")]
    [InlineData("/logs/")]
    public void Unknown_paths_are_not_found_and_nothing_is_listed(string path)
    {
        var called = false;
        var response = FeedRoutes.Handle(FeedRoutes.Parse($"GET {path} HTTP/1.1\r\nHost: 127.0.0.1\r\n"), Port, () => { called = true; return "x"; }, () => { called = true; return "x"; });

        Assert.Equal(404, response.Status);
        Assert.False(called);
    }

    [Theory]
    [InlineData("evil.example:8452")]
    [InlineData("127.0.0.1:9999")]
    [InlineData("192.168.1.5:8452")]
    public void Other_host_names_are_refused_so_web_pages_cannot_read_the_feed(string host)
    {
        Assert.Equal(403, Handle($"GET /cctray.xml HTTP/1.1\r\nHost: {host}\r\n").Status);
    }

    [Theory]
    [InlineData("GET /cctray.xml HTTP/1.1\r\n")]
    [InlineData("GET /cctray.xml HTTP/1.0\r\nUser-Agent: old\r\n")]
    [InlineData("GET /cctray.xml HTTP/1.1\r\nHost:\r\n")]
    public void A_request_without_a_host_is_refused(string head)
    {
        Assert.Equal(403, Handle(head).Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("GET /cctray.xml")]
    [InlineData("GET /cctray.xml HTTP/2.0")]
    [InlineData("get /cctray.xml HTTP/1.1")]
    [InlineData("\u0016\u0003\u0001 hello")]
    public void Requests_that_are_not_http_1_get_bad_request(string head)
    {
        Assert.Equal(400, Handle(head).Status);
    }

    [Fact]
    public void Response_bytes_have_the_length_and_close_the_connection()
    {
        var bytes = FeedRoutes.Encode(new FeedResponse(200, "OK", "application/xml; charset=utf-8", "<é/>"));
        var text = Encoding.UTF8.GetString(bytes);

        Assert.StartsWith("HTTP/1.1 200 OK\r\n", text, StringComparison.Ordinal);
        Assert.Contains("Content-Length: 5\r\n", text, StringComparison.Ordinal);
        Assert.Contains("Connection: close\r\n", text, StringComparison.Ordinal);
        Assert.Contains("Cache-Control: no-store\r\n", text, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\n<é/>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Feed_url_is_on_the_loopback_address()
    {
        Assert.Equal("http://127.0.0.1:8452/cctray.xml", FeedRoutes.Url(8452));
        Assert.Equal("http://127.0.0.1:9000/status.json", FeedRoutes.Url(9000, FeedRoutes.JsonPath));
    }

    // ---------- settings ----------

    [Theory]
    [InlineData(0, AppConfig.MinFeedPort)]
    [InlineData(80, AppConfig.MinFeedPort)]
    [InlineData(8452, 8452)]
    [InlineData(70000, AppConfig.MaxFeedPort)]
    public void Feed_port_is_kept_in_range(int port, int expected)
    {
        var config = new AppConfig { FeedPort = port };
        config.Normalize();
        Assert.Equal(expected, config.FeedPort);
    }

    [Fact]
    public void Feed_is_off_by_default_on_port_8452()
    {
        var config = new AppConfig();
        Assert.False(config.ShareCcTrayFeed);
        Assert.Equal(8452, config.FeedPort);
        Assert.Equal("", config.TeamScreenMonitor);
    }

    [Fact]
    public void Feed_and_team_screen_settings_are_never_exported()
    {
        var config = new AppConfig { ShareCcTrayFeed = true, FeedPort = 9000, TeamScreenMonitor = @"\\.\DISPLAY2" };

        var file = SettingsTransfer.Export(config, includeDocker: true, Now);
        var settings = System.Text.Json.Nodes.JsonNode.Parse(file)!["settings"]!.AsObject();

        Assert.False(settings.ContainsKey("shareCcTrayFeed"));
        Assert.False(settings.ContainsKey("feedPort"));
        Assert.False(settings.ContainsKey("teamScreenMonitor"));

        // Importing a file keeps this PC's feed and display.
        var imported = SettingsTransfer.Read(SettingsTransfer.Export(new AppConfig(), false, Now), config).Config!;
        Assert.True(imported.ShareCcTrayFeed);
        Assert.Equal(9000, imported.FeedPort);
        Assert.Equal(@"\\.\DISPLAY2", imported.TeamScreenMonitor);
    }

    [Fact]
    public void Old_settings_files_load_with_the_feed_off()
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{\"owner\":\"acme\",\"refreshSeconds\":120}");
            var config = AppConfig.Load(path);
            Assert.False(config.ShareCcTrayFeed);
            Assert.Equal(AppConfig.DefaultFeedPort, config.FeedPort);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
