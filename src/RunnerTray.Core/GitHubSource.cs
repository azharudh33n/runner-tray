using System.Text.Json;

namespace RunnerTray;

/// <summary>
/// Reads workflow runs and self-hosted runners from GitHub through <see cref="ApiClient"/>.
/// Never throws: on any failure it returns the last good data, marked stale, with the reason.
/// </summary>
public sealed class GitHubSource : IDataSource
{
    /// <summary>Most repositories checked per refresh (the ones with the newest pushes).</summary>
    public const int MaxRepos = 40;

    /// <summary>Labels GitHub gives every self-hosted runner. Not shown, so the custom labels stand out.</summary>
    internal static readonly string[] DefaultLabels = { "self-hosted", "linux", "x64", "arm64", "windows", "macos" };
    private static readonly TimeSpan RepoListAge = TimeSpan.FromMinutes(10);

    private readonly ApiClient _api;
    private readonly Func<DateTimeOffset> _now;
    private readonly LocalDockerReader _docker;
    private AppConfig _config;

    private string? _login;
    private string? _owner;
    private bool _ownerIsOrg;
    private TokenKind _identityKind;
    private List<string> _repos = new();
    private DateTimeOffset _reposAt = DateTimeOffset.MinValue;
    private string? _installUrl;
    private AccessProblem? _installProblem;
    private bool? _installationFound;
    private bool _ssoRequired;
    private int? _ownerRepoCount;
    private Snapshot? _lastGood;
    private RunInsights _insights = RunInsights.Empty;
    private string? _insightsOwner;

    public GitHubSource(AppConfig config, ApiClient api, Func<DateTimeOffset>? now = null, LocalDockerReader? docker = null)
    {
        _config = config;
        _api = api;
        _now = now ?? (() => DateTimeOffset.Now);
        _docker = docker ?? new LocalDockerReader();
    }

    public ApiClient Api => _api;

    /// <summary>Repositories checked in the last refresh, for diagnostics.</summary>
    public IReadOnlyList<string> WatchedRepos => _repos;

    /// <summary>Login of the signed-in user, read once per sign-in with the identity. Null until known.</summary>
    public string? Login => _login;

    /// <summary>Access to the watched owner as of the last refresh, for diagnostics.</summary>
    public AccessState Access => new(_login, _owner ?? _config.Owner, _installationFound, _ssoRequired);

    /// <summary>Use new settings from the next refresh on.</summary>
    public void UpdateConfig(AppConfig config)
    {
        _config = config;
        ResetIdentity();
    }

    /// <summary>Forget who is signed in, for example after sign-in or sign-out.</summary>
    public void ResetIdentity()
    {
        _login = null;
        _owner = null;
        _reposAt = DateTimeOffset.MinValue;
        _lastGood = null;
        _ssoRequired = false;
    }

    /// <summary>Seed with data saved from the previous session, shown until the first refresh finishes.</summary>
    public void Seed(Snapshot snapshot)
    {
        if (_lastGood is not null)
        {
            return;
        }

        _lastGood = snapshot;
        _insights = snapshot.Insights;
        _insightsOwner = snapshot.Owner;
    }

    public async Task<Snapshot> FetchAsync(CancellationToken ct)
    {
        try
        {
            await EnsureIdentityAsync(ct);
            await EnsureReposAsync(ct);

            var notices = new List<string>();
            var runs = new List<RunInfo>();
            var skipped = 0;
            GitHubException? denied = null;
            foreach (var repo in _repos)
            {
                try
                {
                    runs.AddRange(await GetRunsAsync(repo, ct));
                }
                catch (GitHubException ex) when (ex.Kind is FailureKind.NotFound or FailureKind.Forbidden)
                {
                    skipped++; // Actions turned off, or no access to this repository.
                    if (ex.Kind == FailureKind.Forbidden) denied ??= ex; // may say why: single sign-on, token permission
                }
            }

            var access = AccessCheck.FromError(denied, _owner!, _api.Tokens.Kind, _api.Host) ?? _installProblem;
            _ssoRequired = access?.Kind == AccessProblemKind.SingleSignOn;

            if (skipped > 0)
            {
                notices.Add($"{skipped} repositor{(skipped == 1 ? "y" : "ies")} skipped (Actions off or no access).");
            }

            var runners = await GetRunnersAsync(notices, ct);
            if (_installUrl is not null)
            {
                notices.Add($"RunnerTray is not installed on {_owner}. Install it to see its repositories.");
            }

            // Learn from every run read, also the ones not listed. Another owner has other workflows.
            if (!string.Equals(_insightsOwner, _owner, StringComparison.OrdinalIgnoreCase))
            {
                _insights = RunInsights.Empty;
                _insightsOwner = _owner;
            }

            _insights = _insights.Learn(runs);

            // Every run read, newest first. RunFilter applies the scope filters, then keeps RunCount runs.
            var all = runs.OrderByDescending(r => r.Created).ToList();
            var snapshot = new Snapshot(_owner!, _ownerIsOrg, all, runners, null, _now())
            {
                Insights = _insights,
                DataAt = _now(),
                Notices = notices,
                InstallUrl = _installUrl,
                TokenKind = _api.Tokens.Kind,
                Access = access,
                Host = _api.Host,
            };
            _lastGood = snapshot;
            return snapshot;
        }
        catch (GitHubException ex)
        {
            if (ex.Kind != FailureKind.SignInRequired) Log.Warn($"Refresh failed ({ex.Kind}): {ex.Message}");
            var access = AccessCheck.FromError(ex, _owner ?? _config.Owner, _api.Tokens.Kind, _api.Host);
            _ssoRequired = access?.Kind == AccessProblemKind.SingleSignOn;
            return Stale(ex.Kind, ex.Message, ex.RetryAt) with { Access = access };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Unexpected data from GitHub (changed format) must not crash the app.
            Log.Error("Unexpected error while refreshing", ex);
            return Stale(FailureKind.Unexpected, "Something went wrong while reading GitHub. Details are in the log.", null);
        }
    }

    public Task<IReadOnlyList<LocalJob>> FetchLocalAsync(CancellationToken ct) => _docker.GetJobsAsync(_config, ct);

    /// <summary>One request, only when the user expands a run. ETags make repeated reads free.</summary>
    public async Task<JobsResult> FetchJobsAsync(RunInfo run, CancellationToken ct)
    {
        var owner = _owner ?? _lastGood?.Owner;
        if (string.IsNullOrEmpty(owner))
        {
            return JobsResult.Failed("RunnerTray is still loading. Try again in a moment.");
        }

        try
        {
            using var doc = await _api.GetJsonAsync(
                $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(run.Repo)}/actions/runs/{run.Id}/jobs?per_page=100", ct);
            var jobs = ParseJobs(doc.RootElement);
            return new JobsResult(jobs, null) { Total = Math.Max(TotalCount(doc.RootElement), jobs.Count) };
        }
        catch (GitHubException ex)
        {
            Log.Warn($"Reading jobs failed ({ex.Kind}): {ex.Message}");
            return JobsResult.Failed(ex.Kind switch
            {
                FailureKind.SignInRequired => "Sign in to GitHub to see the jobs.",
                FailureKind.RateLimited => ex.RetryAt is { } at
                    ? $"GitHub rate limit reached. Try again after {at.ToLocalTime():HH:mm}."
                    : "GitHub rate limit reached. Try again later.",
                FailureKind.NotFound or FailureKind.Forbidden => "GitHub did not show the jobs of this run.",
                _ => "Could not read the jobs from GitHub. Try again later.",
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Unexpected data from GitHub must not crash the app.
            Log.Error("Unexpected error while reading jobs", ex);
            return JobsResult.Failed("Something went wrong while reading the jobs. Details are in the log.");
        }
    }

    internal static List<JobInfo> ParseJobs(JsonElement root) => root.GetProperty("jobs").EnumerateArray()
        .Select(j =>
        {
            var conclusion = Str(j, "conclusion");
            return new JobInfo(
                j.GetProperty("id").GetInt64(),
                Str(j, "name"),
                ToState(Str(j, "status"), conclusion),
                conclusion == "skipped",
                FailedStep(j),
                Str(j, "html_url"))
            {
                Labels = j.TryGetProperty("labels", out var labels) && labels.ValueKind == JsonValueKind.Array
                    ? labels.EnumerateArray().Where(l => l.ValueKind == JsonValueKind.String).Select(l => l.GetString()!).ToList()
                    : Array.Empty<string>(),
            };
        })
        .ToList();

    /// <summary>GitHub's total_count: all jobs of the run, also the ones after the first page.</summary>
    internal static int TotalCount(JsonElement root) =>
        root.TryGetProperty("total_count", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out var n) ? n : 0;

    private static string FailedStep(JsonElement job) =>
        job.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array
            ? steps.EnumerateArray()
                .Where(s => Str(s, "conclusion") is "failure" or "timed_out")
                .Select(s => Str(s, "name"))
                .FirstOrDefault() ?? ""
            : "";

    private Snapshot Stale(FailureKind kind, string message, DateTimeOffset? retryAt)
    {
        var baseline = _lastGood ?? Snapshot.Empty(_owner ?? _config.Owner);
        return baseline with
        {
            Error = message,
            At = _now(),
            Failure = kind,
            RetryAt = retryAt,
            TokenKind = _api.Tokens.Kind,
            Access = null,
            Host = _api.Host,
        };
    }

    private async Task EnsureIdentityAsync(CancellationToken ct)
    {
        // A different token source can mean a different account: start over.
        await _api.Tokens.GetTokenAsync(ct);
        if (_login is not null && _identityKind == _api.Tokens.Kind)
        {
            return;
        }

        using var me = await _api.GetJsonAsync("user", ct);
        _login = me.RootElement.GetProperty("login").GetString()!;
        var owner = string.IsNullOrWhiteSpace(_config.Owner) ? _login : _config.Owner.Trim();

        if (string.Equals(owner, _login, StringComparison.OrdinalIgnoreCase))
        {
            _ownerIsOrg = false;
            _ownerRepoCount = RepoCount(me.RootElement);
        }
        else
        {
            using var account = await _api.GetJsonAsync($"users/{Uri.EscapeDataString(owner)}", ct);
            _ownerIsOrg = account.RootElement.GetProperty("type").GetString() == "Organization";
            owner = account.RootElement.GetProperty("login").GetString() ?? owner;
            _ownerRepoCount = RepoCount(account.RootElement);
        }

        _owner = owner;
        _identityKind = _api.Tokens.Kind;
        _reposAt = DateTimeOffset.MinValue;
        Log.Info($"Signed in as {_login}, watching {_owner} ({(_ownerIsOrg ? "organization" : "user")}).");
    }

    /// <summary>Repositories the owner has, as far as this account can tell (public and private counts), or null.</summary>
    private static int? RepoCount(JsonElement account)
    {
        int? total = null;
        foreach (var name in new[] { "public_repos", "total_private_repos" })
        {
            if (account.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var count))
            {
                total = (total ?? 0) + count;
            }
        }

        return total;
    }

    private async Task EnsureReposAsync(CancellationToken ct)
    {
        if (_config.Repos.Count > 0)
        {
            _repos = _config.Repos;
            ForgetInstallation();
            return;
        }

        // The installation found in the last listing still applies until the list is read again.
        if (_now() - _reposAt < RepoListAge)
        {
            return;
        }

        ForgetInstallation();
        var since = _now().AddDays(-_config.LookbackDays);
        // The RunnerTray GitHub App exists on github.com only. On a GitHub Enterprise Server the app of the
        // administrator may be an OAuth app, which has no installations: list the repositories there.
        var found = _api.Tokens.Kind == TokenKind.SignedIn && GitHubHosts.IsDotCom(_api.Host)
            ? await ReposFromInstallationsAsync(ct)
            : await ReposFromListingAsync(since, ct);

        _repos = found
            .Where(r => !r.Archived && r.PushedAt >= since)
            .OrderByDescending(r => r.PushedAt)
            .Select(r => r.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxRepos)
            .ToList();
        _reposAt = _now();
    }

    private void ForgetInstallation()
    {
        _installUrl = null;
        _installProblem = null;
        _installationFound = null;
    }

    private sealed record RepoEntry(string Name, DateTimeOffset PushedAt, bool Archived);

    private static RepoEntry ToRepo(JsonElement r) => new(
        r.GetProperty("name").GetString()!,
        r.TryGetProperty("pushed_at", out var p) && p.ValueKind == JsonValueKind.String ? p.GetDateTimeOffset() : DateTimeOffset.MinValue,
        r.TryGetProperty("archived", out var a) && a.ValueKind == JsonValueKind.True);

    /// <summary>Signed in with the GitHub App: repositories come from the app's installations.</summary>
    private async Task<List<RepoEntry>> ReposFromInstallationsAsync(CancellationToken ct)
    {
        var result = new List<RepoEntry>();
        var installs = await _api.GetPagesAsync("user/installations?per_page=100", 5, _ => true, ct);
        var ids = new List<long>();
        string? selectedOnly = null; // settings page of an installation on selected repositories only
        foreach (var page in installs)
        {
            using (page)
            {
                foreach (var i in page.RootElement.GetProperty("installations").EnumerateArray())
                {
                    if (string.Equals(i.GetProperty("account").GetProperty("login").GetString(), _owner, StringComparison.OrdinalIgnoreCase))
                    {
                        var id = i.GetProperty("id").GetInt64();
                        ids.Add(id);
                        if (Str(i, "repository_selection") == "selected")
                        {
                            var settings = Str(i, "html_url");
                            selectedOnly ??= settings.Length > 0 ? settings : InstallationSettingsUrl(id);
                        }
                    }
                }
            }
        }

        _installationFound = ids.Count > 0;
        if (ids.Count == 0)
        {
            _installUrl = GitHubAppInfo.InstallUrl;
            return result;
        }

        foreach (var id in ids)
        {
            var pages = await _api.GetPagesAsync($"user/installations/{id}/repositories?per_page=100", 10, _ => true, ct);
            foreach (var page in pages)
            {
                using (page)
                {
                    result.AddRange(page.RootElement.GetProperty("repositories").EnumerateArray().Select(ToRepo));
                }
            }
        }

        if (selectedOnly is not null)
        {
            var seen = result.Select(r => r.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            _installProblem = AccessCheck.SomeRepositories(_owner!, seen, _ownerRepoCount, selectedOnly);
        }

        return result;
    }

    private string InstallationSettingsUrl(long id) => _ownerIsOrg
        ? $"https://github.com/organizations/{Uri.EscapeDataString(_owner!)}/settings/installations/{id}"
        : $"https://github.com/settings/installations/{id}";

    /// <summary>Token from the CLI or environment: list repositories sorted by push date, stop at old ones.</summary>
    private async Task<List<RepoEntry>> ReposFromListingAsync(DateTimeOffset since, CancellationToken ct)
    {
        var path = _ownerIsOrg
            ? $"orgs/{Uri.EscapeDataString(_owner!)}/repos?sort=pushed&direction=desc&per_page=100"
            : string.Equals(_owner, _login, StringComparison.OrdinalIgnoreCase)
                ? "user/repos?affiliation=owner&sort=pushed&direction=desc&per_page=100"
                : $"users/{Uri.EscapeDataString(_owner!)}/repos?sort=pushed&direction=desc&per_page=100";

        var result = new List<RepoEntry>();
        var pages = await _api.GetPagesAsync(path, 10, page =>
        {
            var items = page.RootElement.EnumerateArray().Select(ToRepo).ToList();
            return items.Count > 0 && items[^1].PushedAt >= since;
        }, ct);
        foreach (var page in pages)
        {
            using (page)
            {
                result.AddRange(page.RootElement.EnumerateArray().Select(ToRepo));
            }
        }

        return result;
    }

    private async Task<IReadOnlyList<RunInfo>> GetRunsAsync(string repo, CancellationToken ct)
    {
        using var doc = await _api.GetJsonAsync(
            $"repos/{Uri.EscapeDataString(_owner!)}/{Uri.EscapeDataString(repo)}/actions/runs?{RunsQuery()}", ct);
        return doc.RootElement.GetProperty("workflow_runs").EnumerateArray().Select(r => ParseRun(repo, r)).ToList();
    }

    /// <summary>
    /// Scope filters GitHub can apply itself, so the runs read per repository match them: actor for Only my runs,
    /// branch for one exact branch name. RunFilter still checks every run. Other settings give other cache keys.
    /// </summary>
    private string RunsQuery()
    {
        var query = "per_page=5";
        if (_config.OnlyMyRuns && !string.IsNullOrEmpty(_login))
        {
            query += $"&actor={Uri.EscapeDataString(_login)}";
        }

        if (RunFilter.ExactBranch(_config.BranchFilter) is { } branch)
        {
            query += $"&branch={Uri.EscapeDataString(branch)}";
        }

        return query;
    }

    internal static RunInfo ParseRun(string repo, JsonElement r) => new(
        r.GetProperty("id").GetInt64(),
        repo,
        Str(r, "name"),
        Str(r, "head_branch"),
        Str(r, "event"),
        r.TryGetProperty("actor", out var a) && a.ValueKind == JsonValueKind.Object ? Str(a, "login") : "",
        ToState(Str(r, "status"), Str(r, "conclusion")),
        r.GetProperty("created_at").GetDateTimeOffset(),
        r.GetProperty("updated_at").GetDateTimeOffset(),
        Str(r, "html_url"))
    {
        Message = RunLogic.Headline(RunMessage(r)),
        Started = r.TryGetProperty("run_started_at", out var s) && s.ValueKind == JsonValueKind.String ? s.GetDateTimeOffset() : null,
        Status = Str(r, "status"),
        Number = r.TryGetProperty("run_number", out var n) && n.ValueKind == JsonValueKind.Number ? n.GetInt64() : 0,
    };

    /// <summary>
    /// display_title is the pull request title for pull request runs and the commit headline for pushes.
    /// Older responses may lack it; then the head commit message is used.
    /// </summary>
    private static string RunMessage(JsonElement r)
    {
        var title = Str(r, "display_title");
        if (title.Length > 0)
        {
            return title;
        }

        return r.TryGetProperty("head_commit", out var commit) && commit.ValueKind == JsonValueKind.Object ? Str(commit, "message") : "";
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private async Task<IReadOnlyList<RunnerInfo>> GetRunnersAsync(List<string> notices, CancellationToken ct)
    {
        if (!_config.ShowSelfHostedRunners || !_ownerIsOrg)
        {
            return Array.Empty<RunnerInfo>();
        }

        try
        {
            var pages = await _api.GetPagesAsync(
                $"orgs/{Uri.EscapeDataString(_owner!)}/actions/runners?per_page=100", 5, _ => true, ct);
            var runners = new List<RunnerInfo>();
            foreach (var page in pages)
            {
                using (page)
                {
                    runners.AddRange(page.RootElement.GetProperty("runners").EnumerateArray().Select(r => new RunnerInfo(
                        Str(r, "name"),
                        Str(r, "status") == "online",
                        r.TryGetProperty("busy", out var b) && b.ValueKind == JsonValueKind.True,
                        r.GetProperty("labels").EnumerateArray()
                            .Select(l => Str(l, "name"))
                            .Where(l => l.Length > 0 && !DefaultLabels.Contains(l, StringComparer.OrdinalIgnoreCase))
                            .ToList())));
                }
            }

            return runners
                .Where(r => _config.RunnerNameFilter.Length == 0
                            || r.Name.Contains(_config.RunnerNameFilter, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.Busy).ThenByDescending(r => r.Online).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (GitHubException ex) when (ex.Kind is FailureKind.Forbidden or FailureKind.NotFound)
        {
            notices.Add(AccessCheck.RunnersNeedOwner);
            return Array.Empty<RunnerInfo>();
        }
    }

    internal static RunState ToState(string? status, string? conclusion) => status switch
    {
        "completed" => conclusion switch
        {
            "success" => RunState.Success,
            "failure" or "timed_out" or "startup_failure" => RunState.Failure,
            "cancelled" => RunState.Cancelled,
            _ => RunState.Other,
        },
        "in_progress" => RunState.Running,
        _ => RunState.Queued,
    };
}
