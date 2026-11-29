using System.Net;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>Fixes from the whole-product review before stable 1.3.0: settings files, the welcome window, timers, caches.</summary>
public sealed class RobustnessFixTests : IDisposable
{
    private const string BrokenJson = """{ "accounts": [ { "owner": "contoso", "repos": ["web"] } ], "mutedWorkflows": ["api/CI"] oops }""";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"runnertray-fix-{Guid.NewGuid():N}");

    public RobustnessFixTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string ConfigPath => Path.Combine(_dir, "config.json");

    // ---------- saving over a broken config.json ----------

    [Fact]
    public void Saving_settings_made_from_a_broken_file_keeps_a_copy_of_it_once()
    {
        File.WriteAllText(ConfigPath, BrokenJson);
        var loaded = AppConfig.Load(ConfigPath);
        Assert.NotNull(loaded.LoadError);

        var edited = loaded.Clone(); // what the Settings window does
        edited.RunCount = 20;
        var copy = edited.Save(ConfigPath);

        Assert.NotNull(copy);
        Assert.StartsWith(ConfigPath + ".broken-", copy, StringComparison.Ordinal);
        Assert.Equal(BrokenJson, File.ReadAllText(copy));
        Assert.Null(edited.LoadError);
        Assert.Equal(20, AppConfig.Load(ConfigPath).RunCount);
        Assert.Null(edited.Save(ConfigPath)); // the file is fine now: no second copy
        Assert.Single(Directory.GetFiles(_dir, "config.json.broken-*"));
    }

    [Fact]
    public void A_copy_of_settings_from_a_broken_file_keeps_the_error()
    {
        File.WriteAllText(ConfigPath, BrokenJson);
        var loaded = AppConfig.Load(ConfigPath);

        Assert.Equal(loaded.LoadError, loaded.Clone().LoadError);
        Assert.False(loaded.Clone().TrySave(ConfigPath)); // quiet saves (mute, pause) still never replace it
        Assert.Equal(BrokenJson, File.ReadAllText(ConfigPath));
    }

    [Fact]
    public void Settings_imported_over_a_broken_file_keep_the_error_so_saving_keeps_a_copy()
    {
        File.WriteAllText(ConfigPath, BrokenJson);
        var loaded = AppConfig.Load(ConfigPath);

        var import = SettingsTransfer.Read("""{"format":"runnertray-settings","version":1,"settings":{"runCount":25}}""", loaded.Clone());

        Assert.NotNull(import.Config);
        Assert.Equal(loaded.LoadError, import.Config!.LoadError);
        Assert.NotNull(import.Config.Save(ConfigPath));
    }

    [Fact]
    public void A_broken_file_that_cannot_be_copied_is_not_replaced()
    {
        File.WriteAllText(ConfigPath, BrokenJson);
        var loaded = AppConfig.Load(ConfigPath);
        using (new FileStream(ConfigPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => loaded.Clone().Save(ConfigPath));
        }

        Assert.Equal(BrokenJson, File.ReadAllText(ConfigPath));
        Assert.Empty(Directory.GetFiles(_dir, "config.json.broken-*"));
    }

    [Fact]
    public void Saving_settings_from_a_good_file_makes_no_copy()
    {
        var config = AppConfig.Load(ConfigPath); // creates the file
        Assert.Null(config.LoadError);
        Assert.Null(config.Save(ConfigPath));
        Assert.Empty(Directory.GetFiles(_dir, "config.json.broken-*"));
    }

    // ---------- settings folder that cannot be written ----------

    [Fact]
    public void A_missing_file_that_cannot_be_created_gives_defaults_and_says_so()
    {
        var blocker = Path.Combine(_dir, "not-a-folder");
        File.WriteAllText(blocker, "");
        var path = Path.Combine(blocker, "config.json"); // its folder is a file: it cannot be created

        var config = AppConfig.Load(path);

        Assert.Equal(Strings.ConfigNotCreated, config.LoadError);
        Assert.Single(config.Accounts);
        Assert.False(config.TrySave(path));
    }

    // ---------- welcome window ----------

    [Fact]
    public void Welcome_done_without_changes_keeps_the_owner_and_repositories()
    {
        var account = new AccountConfig { Owner = "contoso", Repos = new List<string> { "web", "api" } };

        var changed = WelcomeChoices.Apply(account, "contoso", new[] { "web", "api" }, "CONTOSO", new[] { "web", " api" });

        Assert.False(changed);
        Assert.Equal("contoso", account.Owner);
        Assert.Equal(new[] { "web", "api" }, account.Repos);
    }

    [Fact]
    public void Welcome_changes_only_what_the_user_changed()
    {
        var account = new AccountConfig { Owner = "contoso", Repos = new List<string> { "web" } };

        Assert.True(WelcomeChoices.Apply(account, "contoso", new[] { "web" }, "fabrikam", new[] { "web" }));
        Assert.Equal("fabrikam", account.Owner);
        Assert.Equal(new[] { "web" }, account.Repos);

        Assert.True(WelcomeChoices.Apply(account, "fabrikam", new[] { "web" }, "fabrikam", new[] { "web", "docs" }));
        Assert.Equal("fabrikam", account.Owner);
        Assert.Equal(new[] { "web", "docs" }, account.Repos);
    }

    [Fact]
    public void Welcome_can_clear_the_owner_and_repositories_on_purpose()
    {
        var account = new AccountConfig { Owner = "contoso", Repos = new List<string> { "web" } };

        Assert.True(WelcomeChoices.Apply(account, "contoso", new[] { "web" }, "", Array.Empty<string>()));
        Assert.Equal("", account.Owner);
        Assert.Empty(account.Repos);
    }

    // ---------- local Docker timer ----------

    [Fact]
    public void Refresh_gate_is_busy_while_a_read_runs()
    {
        var gate = new RefreshGate();
        Assert.False(gate.Busy);
        var ticket = gate.Start();
        Assert.True(gate.Busy); // the 5-second timer skips its tick
        Assert.True(gate.Finish(ticket));
        Assert.False(gate.Busy);
    }

    [Fact]
    public void Refresh_gate_drops_a_result_older_than_the_one_used()
    {
        var gate = new RefreshGate();
        var old = gate.Start();
        var newer = gate.Start(); // for example after a settings change

        Assert.True(gate.Finish(newer));
        Assert.False(gate.Finish(old));
        Assert.False(gate.Busy);
    }

    [Fact]
    public void Refresh_gate_uses_results_that_finish_in_order()
    {
        var gate = new RefreshGate();
        var first = gate.Start();
        var second = gate.Start();

        Assert.True(gate.Finish(first));
        Assert.True(gate.Finish(second));
    }

    // ---------- proxy ----------

    [Fact]
    public void Requests_sign_in_to_a_proxy_as_the_windows_user()
    {
        using var handler = HttpHandlers.Create();
        Assert.Same(CredentialCache.DefaultCredentials, handler.DefaultProxyCredentials);
    }

    // ---------- response cache on disk ----------

    [Fact]
    public void Response_cache_deletes_files_not_used_for_14_days()
    {
        var now = DateTime.UtcNow;
        var cache = new ResponseCache(_dir);
        cache.Put("fresh", new CachedResponse("e1", "{}", null));
        cache.Put("old", new CachedResponse("e2", "{}", null));
        var oldFile = Directory.GetFiles(_dir).Single(f => File.ReadAllText(f).Contains("e2", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(oldFile, now - TimeSpan.FromDays(15));

        Assert.Equal(1, cache.Prune(now));
        Assert.False(File.Exists(oldFile));
        Assert.Single(Directory.GetFiles(_dir));
        Assert.True(new ResponseCache(_dir).TryGet("fresh", out _));
    }

    [Fact]
    public void Response_cache_keeps_at_most_the_newest_files()
    {
        var now = DateTime.UtcNow;
        var cache = new ResponseCache(_dir);
        for (var i = 0; i < 5; i++)
        {
            cache.Put($"key{i}", new CachedResponse($"e{i}", "{}", null));
        }

        var files = Directory.GetFiles(_dir).OrderBy(f => f, StringComparer.Ordinal).ToList();
        for (var i = 0; i < files.Count; i++)
        {
            File.SetLastWriteTimeUtc(files[i], now - TimeSpan.FromMinutes(i));
        }

        Assert.Equal(2, cache.Prune(now, maxFiles: 3));
        Assert.Equal(files.Take(3), Directory.GetFiles(_dir).OrderBy(f => f, StringComparer.Ordinal));
    }

    [Fact]
    public void Response_cache_prunes_when_it_starts()
    {
        var cache = new ResponseCache(_dir);
        cache.Put("old", new CachedResponse("e", "{}", null));
        File.SetLastWriteTimeUtc(Directory.GetFiles(_dir).Single(), DateTime.UtcNow - TimeSpan.FromDays(30));

        Assert.False(new ResponseCache(_dir).TryGet("old", out _));
    }

    // ---------- update notification ----------

    [Fact]
    public void Update_ready_is_said_once_per_version()
    {
        var state = new UpdateState();
        Assert.False(state.Announce());

        state.Found("1.3.1");
        Assert.True(state.Announce());
        Assert.False(state.Announce()); // the next check, 6 hours later

        state.Found("1.3.2");
        Assert.True(state.Announce());
    }

    // ---------- gh and docker from PATH ----------

    [Fact]
    public void Tools_are_found_on_path_only()
    {
        var tools = Path.Combine(_dir, "tools");
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(tools, "gh.exe") };

        Assert.Equal(Path.Combine(tools, "gh.exe"), Proc.FindOnPath("gh", $".;bin;\"{tools}\"", files.Contains));
        Assert.Null(Proc.FindOnPath("docker", $".;{tools}", files.Contains));
    }

    [Fact]
    public void Relative_path_folders_are_skipped()
    {
        var current = Path.GetFullPath("gh.exe"); // a gh.exe in the current folder must never be used

        Assert.Null(Proc.FindOnPath("gh", @".;.\bin", f => f.EndsWith("gh.exe", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(current, Proc.FindOnPath(current, "", _ => false));
    }

    // ---------- GitHub CLI token ----------

    [Fact]
    public async Task No_token_from_gh_is_remembered_for_60_seconds()
    {
        var now = new DateTime(2026, 11, 13, 12, 0, 0, DateTimeKind.Utc);
        var calls = 0;
        var source = new GitHubCliTokenSource(_ => { calls++; return Task.FromResult<string?>(null); }, now: () => now);

        Assert.Null(await source.GetTokenAsync(CancellationToken.None));
        Assert.Null(await source.GetTokenAsync(CancellationToken.None));
        now = now.AddSeconds(59);
        Assert.Null(await source.GetTokenAsync(CancellationToken.None));
        Assert.Equal(1, calls);

        now = now.AddSeconds(2);
        await source.GetTokenAsync(CancellationToken.None);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task A_token_from_gh_is_remembered_for_10_minutes()
    {
        var now = new DateTime(2026, 11, 13, 12, 0, 0, DateTimeKind.Utc);
        var calls = 0;
        var source = new GitHubCliTokenSource(_ => { calls++; return Task.FromResult<string?>("t"); }, now: () => now);

        await source.GetTokenAsync(CancellationToken.None);
        now = now.AddMinutes(9);
        Assert.Equal("t", await source.GetTokenAsync(CancellationToken.None));
        Assert.Equal(1, calls);
        now = now.AddMinutes(2);
        await source.GetTokenAsync(CancellationToken.None);
        Assert.Equal(2, calls);
    }

    // ---------- "still failing" told twice ----------

    private static readonly DateTimeOffset T = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static RunInfo Run(long id, RunState state, int minutes) =>
        new(id, "api", "CI", "main", "push", "jlee", state, T.AddMinutes(minutes), T.AddMinutes(minutes + 1), $"https://github.com/acme/api/actions/runs/{id}");

    private static Snapshot Runs(params RunInfo[] runs) => new("acme", true, runs, Array.Empty<RunnerInfo>(), null, T);

    [Fact]
    public void A_failed_run_that_leaves_and_comes_back_is_not_told_again()
    {
        var config = new AppConfig();
        var memory = NotificationPolicy.Evaluate(NotificationMemory.Empty, Runs(Run(1, RunState.Failure, 0)), config, T, false).Memory;

        var failedAgain = NotificationPolicy.Evaluate(memory, Runs(Run(2, RunState.Failure, 5), Run(1, RunState.Failure, 0)), config, T.AddMinutes(6), false);
        Assert.Equal(NotificationKind.StillFailing, Assert.Single(failedAgain.Notifications).Kind);

        // Run 2 drops out of the newest runs (another workflow's runs push it out), then comes back.
        var left = NotificationPolicy.Evaluate(failedAgain.Memory, Runs(Run(1, RunState.Failure, 0)), config, T.AddMinutes(7), false);
        var back = NotificationPolicy.Evaluate(left.Memory, Runs(Run(2, RunState.Failure, 5), Run(1, RunState.Failure, 0)), config, T.AddMinutes(8), false);

        Assert.Empty(left.Notifications);
        Assert.Empty(back.Notifications);
    }

    [Fact]
    public void A_run_that_comes_back_with_a_new_state_is_told_and_gone_runs_are_forgotten_after_a_day()
    {
        var config = new AppConfig();
        var memory = NotificationPolicy.Evaluate(NotificationMemory.Empty, Runs(Run(1, RunState.Running, 0)), config, T, false).Memory;
        var left = NotificationPolicy.Evaluate(memory, Runs(), config, T.AddMinutes(1), false).Memory;

        var back = NotificationPolicy.Evaluate(left, Runs(Run(1, RunState.Failure, 0)), config, T.AddMinutes(2), false);
        Assert.Equal(NotificationKind.Failed, Assert.Single(back.Notifications).Kind);

        var gone = NotificationPolicy.Evaluate(back.Memory, Runs(), config, T.AddMinutes(3), false).Memory;
        Assert.Single(gone.Gone);
        var later = NotificationPolicy.Evaluate(gone, Runs(), config, T.AddHours(25), false).Memory;
        Assert.Empty(later.Gone); // forgotten after 24 hours
    }
}
