using System.Text.Json;

namespace RunnerTray;

/// <summary>
/// Reads "My pull requests" through <see cref="ApiClient"/>: the signed-in user's open pull requests with the
/// checks state of their head commit, and the pull requests that wait for the user's review.
/// Bounded: at most one refresh every <see cref="MinInterval"/> and at most <see cref="MaxRequests"/> requests
/// per refresh. The checks of a commit are read again only when the head commit changed, while checks run,
/// or after <see cref="FinalChecksAge"/> (a re-run on the same commit). Never throws for GitHub errors.
/// One instance per account: S1 creates one for each signed-in account.
/// </summary>
public sealed class PullRequestSource
{
    /// <summary>Most requests in one refresh, the two searches included.</summary>
    public const int MaxRequests = 25;

    /// <summary>Most pull requests read by each search.</summary>
    public const int MaxPullRequests = 20;

    /// <summary>Most check runs read per commit.</summary>
    public const int MaxCheckRuns = 50;

    /// <summary>Shortest time between two refreshes.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(2);

    /// <summary>Passing or failing checks on an unchanged commit are read again after this time, for re-runs.</summary>
    public static readonly TimeSpan FinalChecksAge = TimeSpan.FromMinutes(10);

    private readonly ApiClient _api;
    private readonly string _login;
    private readonly Func<DateTimeOffset> _now;
    private readonly Dictionary<(string Repo, int Number), Known> _known = new();
    private DateTimeOffset? _lastFetch;
    private PullRequestResult _last = PullRequestResult.Empty;
    private bool _stopped;

    /// <param name="api">The account's API client: serial requests, ETags, rate limits.</param>
    /// <param name="login">The account's login. Used in the search queries.</param>
    /// <param name="now">Clock for tests.</param>
    public PullRequestSource(ApiClient api, string login, Func<DateTimeOffset>? now = null)
    {
        _api = api;
        _login = (login ?? "").Trim();
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>The account's login.</summary>
    public string Login => _login;

    /// <summary>True after GitHub refused access for lack of a permission. Polling stops until a new source is made.</summary>
    public bool Stopped => _stopped;

    /// <summary>The pull requests of the last refresh.</summary>
    public PullRequestResult Last => _last;

    /// <summary>True when a refresh now would read GitHub: not stopped and the minimum interval has passed.</summary>
    public bool Due => !_stopped && (_lastFetch is not { } at || _now() - at >= MinInterval);

    /// <summary>
    /// Reads the pull requests, or returns the last result when a refresh is not due. Errors come back in
    /// <see cref="PullRequestResult.Error"/> with the last good pull requests.
    /// </summary>
    public async Task<PullRequestResult> FetchAsync(CancellationToken ct)
    {
        if (!Due)
        {
            return _last with { PermissionProblem = null, Requests = 0 };
        }

        _lastFetch = _now();
        var budget = new Budget(MaxRequests);
        List<PullRequestInfo> found = new();
        try
        {
            var mine = await SearchAsync("author", budget, ct);
            var review = budget.Left > 0 ? await SearchAsync("review-requested", budget, ct) : null;

            var reviewKeys = (review ?? new List<SearchItem>()).Select(i => i.Key).ToHashSet();
            var seen = new HashSet<(string, int)>();
            foreach (var item in mine.Concat(review ?? new List<SearchItem>()))
            {
                if (seen.Add(item.Key))
                {
                    found.Add(ToInfo(item, reviewKeys.Contains(item.Key)));
                }
            }

            // Last refresh's review requests stay while the second search could not run (no budget left).
            if (review is null)
            {
                found.AddRange(_last.PullRequests.Where(p => p.ReviewRequestedFromMe && seen.Add(p.Key)));
            }

            await ReadChecksAsync(found, mine, budget, ct);
            ForgetClosed(found);
            _last = new PullRequestResult(Order(found), null) { Requests = budget.Used };
            return _last;
        }
        catch (PermissionMissingException missing)
        {
            _stopped = true;
            Log.Warn($"Pull requests: {missing.Problem.Message} Polling stopped until the settings change.");
            _last = new PullRequestResult(Order(found.Count > 0 ? found : _last.PullRequests.ToList()), null)
            {
                PermissionProblem = missing.Problem,
                Requests = budget.Used,
            };
            return _last;
        }
        catch (GitHubException ex)
        {
            if (ex.Kind != FailureKind.SignInRequired) Log.Warn($"Reading pull requests failed ({ex.Kind}): {ex.Message}");
            return _last with { Error = ex.Message, PermissionProblem = null, Requests = budget.Used };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Unexpected data from GitHub (changed format) must not crash the app.
            Log.Error("Unexpected error while reading pull requests", ex);
            return _last with { Error = Strings.PrReadError, PermissionProblem = null, Requests = budget.Used };
        }
    }

    /// <summary>The login for the search, or @me when it is not known.</summary>
    private string Who => _login.Length > 0 ? Uri.EscapeDataString(_login) : "@me";

    /// <summary>One search: "author" (my pull requests) or "review-requested" (they wait for my review).</summary>
    internal string SearchPath(string qualifier) =>
        $"search/issues?q=is:pr+is:open+{qualifier}:{Who}+archived:false&per_page={MaxPullRequests}";

    private async Task<List<SearchItem>> SearchAsync(string qualifier, Budget budget, CancellationToken ct)
    {
        budget.Take();
        var path = SearchPath(qualifier);
        using var doc = await Get(path, "Pull requests: read", ct);
        return ParseSearch(doc.RootElement);
    }

    /// <summary>
    /// Head commit and checks for the user's own pull requests, oldest read first, within the budget. A pull request
    /// that GitHub refuses (403 or 404) is skipped until it changes. Only when GitHub refuses every read of one kind
    /// for a missing permission ("Resource not accessible by ...") does polling stop with the hint.
    /// </summary>
    private async Task ReadChecksAsync(List<PullRequestInfo> found, List<SearchItem> mine, Budget budget, CancellationToken ct)
    {
        var now = _now();
        var tally = new Tally();
        var order = mine
            .OrderBy(i => _known.TryGetValue(i.Key, out var k) ? k.ChecksAt : DateTimeOffset.MinValue)
            .ThenByDescending(i => i.Updated)
            .ToList();
        foreach (var item in order)
        {
            _known.TryGetValue(item.Key, out var known);
            if (known is { Skipped: true } && known.Updated == item.Updated)
            {
                continue; // refused before and not changed since: no request
            }

            var sha = known?.Sha;
            if (known is null || sha is null || known.Updated != item.Updated)
            {
                if (!budget.Take())
                {
                    break;
                }

                sha = await HeadShaAsync(item, tally, ct);
                if (sha is null)
                {
                    // Single sign-on, an IP allow list, a token policy, or the pull request is gone: no checks.
                    _known[item.Key] = (known ?? new Known()) with { Updated = item.Updated, Sha = null, Skipped = true, ChecksAt = DateTimeOffset.MinValue };
                    continue;
                }

                known = (known ?? new Known()) with { Updated = item.Updated, Skipped = false };
                _known[item.Key] = known;
            }

            var reread = known!.Sha != sha
                         || known.Checks is ChecksState.Running or ChecksState.None
                         || now - known.ChecksAt >= FinalChecksAge;
            if (reread)
            {
                if (!budget.Take())
                {
                    known = known with { Sha = null }; // read the head again next time, then its checks
                    _known[item.Key] = known;
                    break;
                }

                var checks = await ChecksAsync(item, sha, tally, ct);
                if (checks is null)
                {
                    _known[item.Key] = known with { Skipped = true, ChecksAt = DateTimeOffset.MinValue }; // the checks shown were of an older commit
                    continue;
                }

                known = known with { Sha = sha, Checks = checks.Value.State, FailingName = checks.Value.Name, FailingUrl = checks.Value.Url, ChecksAt = now };
                _known[item.Key] = known;
            }
        }

        if (tally.EveryReadRefused() is { } problem)
        {
            throw new PermissionMissingException(problem);
        }

        for (var i = 0; i < found.Count; i++)
        {
            if (!found[i].ReviewRequestedFromMe && _known.TryGetValue(found[i].Key, out var k) && k.ChecksAt != DateTimeOffset.MinValue)
            {
                found[i] = found[i] with { Checks = k.Checks, FailingCheck = k.FailingName, FailingCheckUrl = k.FailingUrl, ChecksKnown = true };
            }
        }
    }

    private async Task<string?> HeadShaAsync(SearchItem item, Tally tally, CancellationToken ct)
    {
        using var doc = await TryGet($"repos/{RepoPath(item.Repo)}/pulls/{item.Number}", "Pull requests: read", tally, ct);
        return doc is not null && doc.RootElement.TryGetProperty("head", out var head) && head.ValueKind == JsonValueKind.Object ? Str(head, "sha") : null;
    }

    private async Task<(ChecksState State, string Name, string Url)?> ChecksAsync(SearchItem item, string sha, Tally tally, CancellationToken ct)
    {
        using var doc = await TryGet($"repos/{RepoPath(item.Repo)}/commits/{Uri.EscapeDataString(sha)}/check-runs?per_page={MaxCheckRuns}", "Checks: read", tally, ct);
        return doc is null ? null : Combine(doc.RootElement);
    }

    /// <summary>
    /// GET for one pull request. A 403 or 404 skips only this pull request (null): single sign-on, an IP allow
    /// list or a token policy on one organization must not stop the others. The tally counts the reads.
    /// </summary>
    private async Task<JsonDocument?> TryGet(string path, string permission, Tally tally, CancellationToken ct)
    {
        try
        {
            var doc = await _api.GetJsonAsync(path, ct);
            tally.Read(permission);
            return doc;
        }
        catch (GitHubException ex) when (ex.Kind is FailureKind.Forbidden or FailureKind.NotFound)
        {
            Log.Info($"Pull requests: {path} skipped ({ex.Status}: {ex.ApiMessage}).");
            if (IsPermissionRefusal(ex))
            {
                tally.Refused(permission, Problem(ex, permission));
            }

            return null;
        }
    }

    /// <summary>
    /// GET for the two searches. A refusal stops polling with the hint: 403 (not single sign-on), or 404 when
    /// GitHub names the permission it wants.
    /// </summary>
    private async Task<JsonDocument> Get(string path, string permission, CancellationToken ct)
    {
        try
        {
            return await _api.GetJsonAsync(path, ct);
        }
        catch (GitHubException ex) when (ex.Kind == FailureKind.Forbidden && !IsSingleSignOn(ex)
                                         || ex.Kind == FailureKind.NotFound && ex.Headers.ContainsKey("X-Accepted-GitHub-Permissions"))
        {
            throw new PermissionMissingException(Problem(ex, permission));
        }
    }

    /// <summary>The hint, naming the permission GitHub asked for (X-Accepted-GitHub-Permissions) or the given one.</summary>
    private AccessProblem Problem(GitHubException ex, string permission)
    {
        ex.Headers.TryGetValue("X-Accepted-GitHub-Permissions", out var accepted);
        var name = string.IsNullOrWhiteSpace(accepted) ? permission : AccessCheck.PermissionName(accepted);
        return AccessCheck.PullRequestsPermission(name, _api.Tokens.Kind, _api.Host);
    }

    /// <summary>
    /// GitHub's answer for a token or app without a permission: 403 "Resource not accessible by integration"
    /// (or "by personal access token"). An IP allow list or a token policy answers 403 with other words.
    /// </summary>
    private static bool IsPermissionRefusal(GitHubException ex) =>
        ex.Status == 403 && !IsSingleSignOn(ex) && ex.ApiMessage.StartsWith("Resource not accessible by", StringComparison.OrdinalIgnoreCase);

    private static bool IsSingleSignOn(GitHubException ex) =>
        ex.Status == 403 && ex.Headers.TryGetValue("X-GitHub-SSO", out var sso) && sso.StartsWith("required", StringComparison.OrdinalIgnoreCase);

    private static string RepoPath(string repo) =>
        string.Join("/", repo.Split('/', 2).Select(Uri.EscapeDataString));

    private void ForgetClosed(List<PullRequestInfo> found)
    {
        var open = found.Select(p => p.Key).ToHashSet();
        foreach (var key in _known.Keys.Where(k => !open.Contains(k)).ToList())
        {
            _known.Remove(key);
        }
    }

    /// <summary>Failing first, then running, then the ones that wait for a review; newest first in each.</summary>
    public static List<PullRequestInfo> Order(IEnumerable<PullRequestInfo> pullRequests) => pullRequests
        .OrderBy(p => p.ReviewRequestedFromMe ? 2 : p.Checks switch { ChecksState.Failing => 0, ChecksState.Running => 1, _ => 2 })
        .ThenByDescending(p => p.Updated)
        .ToList();

    private static PullRequestInfo ToInfo(SearchItem i, bool reviewRequested) =>
        new(i.Repo, i.Number, i.Title, i.Url, i.Author, i.Draft, reviewRequested, ChecksState.None, "", "", i.Updated);

    internal sealed record SearchItem(string Repo, int Number, string Title, string Url, string Author, bool Draft, DateTimeOffset Updated)
    {
        public (string, int) Key => (Repo.ToLowerInvariant(), Number);
    }

    /// <summary>Pull requests from a search/issues answer. Items that are not pull requests are left out.</summary>
    internal static List<SearchItem> ParseSearch(JsonElement root)
    {
        var result = new List<SearchItem>();
        if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var i in items.EnumerateArray())
        {
            var repo = RepoName(Str(i, "repository_url"));
            if (!i.TryGetProperty("pull_request", out _) || repo.Length == 0
                || !i.TryGetProperty("number", out var n) || !n.TryGetInt32(out var number))
            {
                continue;
            }

            result.Add(new SearchItem(
                repo,
                number,
                RunLogic.Headline(Str(i, "title"), 120),
                Str(i, "html_url"),
                i.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object ? Str(u, "login") : "",
                i.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True,
                i.TryGetProperty("updated_at", out var t) && t.ValueKind == JsonValueKind.String ? t.GetDateTimeOffset() : DateTimeOffset.MinValue));
        }

        return result;
    }

    /// <summary>"acme/web" from "https://api.github.com/repos/acme/web" (also a GitHub Enterprise Server address).</summary>
    internal static string RepoName(string repositoryUrl)
    {
        var at = repositoryUrl.LastIndexOf("/repos/", StringComparison.Ordinal);
        if (at < 0)
        {
            return "";
        }

        var name = repositoryUrl[(at + "/repos/".Length)..].Trim('/');
        return name.Count(c => c == '/') == 1 ? name : "";
    }

    /// <summary>
    /// One state for all check runs of a commit: failing when any failed (the first one is named), else
    /// running when any has not finished, else passing; none when there are no checks.
    /// </summary>
    internal static (ChecksState State, string Name, string Url) Combine(JsonElement root)
    {
        if (!root.TryGetProperty("check_runs", out var runs) || runs.ValueKind != JsonValueKind.Array || runs.GetArrayLength() == 0)
        {
            return (ChecksState.None, "", "");
        }

        var running = false;
        foreach (var run in runs.EnumerateArray())
        {
            if (Str(run, "status") != "completed")
            {
                running = true;
                continue;
            }

            if (Str(run, "conclusion") is "failure" or "timed_out" or "cancelled" or "action_required" or "startup_failure")
            {
                return (ChecksState.Failing, Str(run, "name"), Str(run, "html_url"));
            }
        }

        return (running ? ChecksState.Running : ChecksState.Passing, "", "");
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    /// <summary>What was read about one pull request: its last update, head commit and checks.</summary>
    private sealed record Known
    {
        public DateTimeOffset Updated { get; init; }

        public string? Sha { get; init; }

        public ChecksState Checks { get; init; }

        public string FailingName { get; init; } = "";

        public string FailingUrl { get; init; } = "";

        public DateTimeOffset ChecksAt { get; init; } = DateTimeOffset.MinValue;

        /// <summary>GitHub refused this pull request (403 or 404): not read again until it is updated.</summary>
        public bool Skipped { get; init; }
    }

    /// <summary>Per permission, the reads that worked and the refusals for lack of it, in one refresh.</summary>
    private sealed class Tally
    {
        private readonly Dictionary<string, int> _read = new();
        private readonly Dictionary<string, AccessProblem> _refused = new();

        public void Read(string permission) => _read[permission] = _read.GetValueOrDefault(permission) + 1;

        public void Refused(string permission, AccessProblem problem) => _refused.TryAdd(permission, problem);

        /// <summary>The hint when every read that needs one permission was refused for lack of it. Null otherwise.</summary>
        public AccessProblem? EveryReadRefused() =>
            _refused.FirstOrDefault(r => _read.GetValueOrDefault(r.Key) == 0).Value;
    }

    /// <summary>Counts requests in one refresh.</summary>
    private sealed class Budget
    {
        private readonly int _max;

        public Budget(int max) => _max = max;

        public int Used { get; private set; }

        public int Left => _max - Used;

        /// <summary>Takes one request. False when none is left.</summary>
        public bool Take()
        {
            if (Used >= _max)
            {
                return false;
            }

            Used++;
            return true;
        }
    }

    private sealed class PermissionMissingException : Exception
    {
        public PermissionMissingException(AccessProblem problem)
            : base(problem.Message)
        {
            Problem = problem;
        }

        public AccessProblem Problem { get; }
    }
}

/// <summary>Kinds of pull request notification.</summary>
public enum PullRequestEventKind { ChecksFailed, ChecksPassed, ReviewRequested }

/// <summary>One pull request change to tell the user about.</summary>
public sealed record PullRequestEvent(PullRequestEventKind Kind, PullRequestInfo PullRequest);

/// <summary>What the pull request notifications remember between refreshes. Start with <see cref="Empty"/>.</summary>
/// <param name="Checks">The last known checks state of each pull request whose checks were read.</param>
/// <param name="Reviews">Pull requests that waited for the user's review.</param>
/// <param name="Loaded">False until the first refresh: nothing is told about the first load.</param>
public sealed record PullRequestMemory(
    IReadOnlyDictionary<(string Repo, int Number), ChecksState> Checks,
    IReadOnlySet<(string Repo, int Number)> Reviews,
    bool Loaded)
{
    public static readonly PullRequestMemory Empty = new(
        new Dictionary<(string, int), ChecksState>(), new HashSet<(string, int)>(), false);
}

/// <summary>
/// Decides which pull request notifications to show: the user's pull request's checks turn failing, its checks
/// turn green, or a review is requested from the user. Each once per change, never on the first load.
/// </summary>
public static class PullRequestNotifications
{
    /// <summary>Compares a refresh with the memory and returns the new memory and the events to show.</summary>
    /// <param name="previous">Memory from the last refresh, or <see cref="PullRequestMemory.Empty"/>.</param>
    /// <param name="pullRequests">A successful refresh.</param>
    /// <param name="config">NotifyPullRequests and the pause.</param>
    /// <param name="now">Current time.</param>
    /// <param name="windowsQuiet">True while a full-screen app or a presentation runs.</param>
    public static (PullRequestMemory Memory, IReadOnlyList<PullRequestEvent> Events) Evaluate(
        PullRequestMemory previous, IReadOnlyList<PullRequestInfo> pullRequests, AppConfig config, DateTimeOffset now, bool windowsQuiet)
    {
        var checks = new Dictionary<(string, int), ChecksState>();
        var reviews = new HashSet<(string, int)>();
        var events = new List<PullRequestEvent>();
        foreach (var pr in pullRequests)
        {
            if (pr.ReviewRequestedFromMe)
            {
                reviews.Add(pr.Key);
                if (previous.Loaded && !previous.Reviews.Contains(pr.Key))
                {
                    events.Add(new PullRequestEvent(PullRequestEventKind.ReviewRequested, pr));
                }

                continue;
            }

            if (!pr.ChecksKnown)
            {
                if (previous.Checks.TryGetValue(pr.Key, out var kept)) checks[pr.Key] = kept; // not read this time
                continue;
            }

            checks[pr.Key] = pr.Checks;
            if (!previous.Loaded || !previous.Checks.TryGetValue(pr.Key, out var before) || before == pr.Checks)
            {
                continue; // the first known state of a pull request is not a change
            }

            if (pr.Checks == ChecksState.Failing)
            {
                events.Add(new PullRequestEvent(PullRequestEventKind.ChecksFailed, pr));
            }
            else if (pr.Checks == ChecksState.Passing)
            {
                events.Add(new PullRequestEvent(PullRequestEventKind.ChecksPassed, pr));
            }
        }

        var memory = new PullRequestMemory(checks, reviews, true);
        if (!config.NotifyPullRequests || !NotificationPolicy.CanNotifyNow(config, now, windowsQuiet))
        {
            return (memory, Array.Empty<PullRequestEvent>());
        }

        return (memory, events);
    }

    /// <summary>One notification for the events of one refresh, or null when there are none.</summary>
    public static NotificationMessage? Message(IReadOnlyList<PullRequestEvent> events)
    {
        if (events.Count == 0)
        {
            return null;
        }

        var isError = events.Any(e => e.Kind == PullRequestEventKind.ChecksFailed);
        var first = events.OrderBy(e => e.Kind).First();
        if (events.Count == 1)
        {
            var pr = first.PullRequest;
            var text = first.Kind switch
            {
                PullRequestEventKind.ChecksFailed when pr.FailingCheck.Length > 0 => pr.Title + Environment.NewLine + Lang.Format(Strings.PrCheckFailed, pr.FailingCheck),
                PullRequestEventKind.ReviewRequested => pr.Title + Environment.NewLine + Lang.Format(Strings.PrAsksForReview, pr.Author),
                _ => pr.Title,
            };
            return new NotificationMessage($"{Headline(first)}: {pr.Repo} #{pr.Number}", text, isError, ClickUrl(first));
        }

        var lines = events.OrderBy(e => e.Kind).Take(NotificationPolicy.MaxLines)
            .Select(e => $"{e.PullRequest.Repo} #{e.PullRequest.Number}: {LowerHeadline(e)}").ToList();
        if (events.Count > NotificationPolicy.MaxLines)
        {
            lines.Add(Lang.Format(Strings.NotifyAndMore, events.Count - NotificationPolicy.MaxLines));
        }

        return new NotificationMessage(Lang.Format(Strings.PrUpdates, events.Count), string.Join(Environment.NewLine, lines), isError, ClickUrl(first));
    }

    /// <summary>"Checks failed", "Ready to merge" (green checks, not a draft), "Checks passed" or "Review requested".</summary>
    public static string Headline(PullRequestEvent e) => e.Kind switch
    {
        PullRequestEventKind.ChecksFailed => Strings.PrChecksFailed,
        PullRequestEventKind.ChecksPassed => e.PullRequest.IsDraft ? Strings.PrChecksPassed : Strings.PrReadyToMerge,
        _ => Strings.PrReviewRequested,
    };

    /// <summary>The headline inside a line: "checks failed", "ready to merge" and so on.</summary>
    private static string LowerHeadline(PullRequestEvent e) => e.Kind switch
    {
        PullRequestEventKind.ChecksFailed => Strings.PrChecksFailedLower,
        PullRequestEventKind.ChecksPassed => e.PullRequest.IsDraft ? Strings.PrChecksPassedLower : Strings.PrReadyToMergeLower,
        _ => Strings.PrReviewRequestedLower,
    };

    /// <summary>The failing check's page for a failure, otherwise the pull request.</summary>
    private static string ClickUrl(PullRequestEvent e) =>
        e.Kind == PullRequestEventKind.ChecksFailed && e.PullRequest.FailingCheckUrl.Length > 0 ? e.PullRequest.FailingCheckUrl : e.PullRequest.Url;
}

/// <summary>The status mark of a pull request row. The panel draws a shape for each, so colour is not the only sign.</summary>
public enum PullRequestMark { Failing, Running, Passing, Review, NoChecks, Unknown }

/// <summary>How one row (or the section header) of My pull requests looks and reads.</summary>
/// <param name="Mark">The status mark.</param>
/// <param name="Color">The colour role of the mark.</param>
/// <param name="Words">The state in words, for screen readers.</param>
/// <param name="Subtitle">The second line.</param>
public sealed record PullRequestLook(PullRequestMark Mark, ColorRole Color, string Words, string Subtitle);

/// <summary>Text and marks for the My pull requests section of the panel.</summary>
public static class PullRequestView
{
    /// <summary>
    /// One row: the repository, then the failing check, "checks running", "ready to merge" or "waiting for your review".
    /// </summary>
    public static PullRequestLook Row(PullRequestInfo pr)
    {
        string Sub(string state) => $"{pr.Repo}  ·  " + (pr.IsDraft ? Lang.Format(Strings.PrDraft, state) : state);
        if (pr.ReviewRequestedFromMe)
        {
            return new(PullRequestMark.Review, ColorRole.Yellow, Strings.PrReviewRequested, Sub(Strings.PrWaitingForReview));
        }

        if (!pr.ChecksKnown)
        {
            return new(PullRequestMark.Unknown, ColorRole.Gray, Strings.PrChecksNotRead, Sub(Strings.PrChecksNotReadLower));
        }

        return pr.Checks switch
        {
            ChecksState.Failing => new(PullRequestMark.Failing, ColorRole.Red, Strings.PrChecksFailing,
                Sub(pr.FailingCheck.Length > 0 ? Lang.Format(Strings.PrCheckFailed, pr.FailingCheck) : Strings.PrChecksFailingLower)),
            ChecksState.Running => new(PullRequestMark.Running, ColorRole.Blue, Strings.PrChecksRunning, Sub(Strings.PrChecksRunningLower)),
            ChecksState.Passing => new(PullRequestMark.Passing, ColorRole.Green, Strings.PrChecksPassed,
                Sub(pr.IsDraft ? Strings.PrChecksPassedLower : Strings.PrReadyToMergeLower)),
            _ => new(PullRequestMark.NoChecks, ColorRole.Gray, Strings.PrNoChecks, Sub(Strings.PrNoChecksLower)),
        };
    }

    /// <summary>
    /// The section header: counts such as "1 failing · 1 running · 1 waits for your review", with the mark of the
    /// most urgent one (failing, then review, then running, then passing).
    /// </summary>
    public static PullRequestLook Summary(IReadOnlyList<PullRequestInfo> pullRequests)
    {
        var rows = pullRequests.Select(Row).ToList();
        int Count(PullRequestMark m) => rows.Count(r => r.Mark == m);
        var failing = Count(PullRequestMark.Failing);
        var running = Count(PullRequestMark.Running);
        var review = Count(PullRequestMark.Review);
        var passing = Count(PullRequestMark.Passing);

        var parts = new List<string>();
        if (failing > 0) parts.Add(Lang.Format(Strings.PrSummaryFailing, failing));
        if (running > 0) parts.Add(Lang.Format(Strings.PrSummaryRunning, running));
        if (passing > 0) parts.Add(Lang.Format(Strings.PrSummaryReady, passing));
        if (review > 0) parts.Add(Lang.Plural(review, Strings.PrSummaryReviewOne, Strings.PrSummaryReviewOther));
        var mine = pullRequests.Count - review;
        if (parts.Count == 0) parts.Add(Lang.Format(Strings.PrSummaryOpen, mine));
        var text = string.Join("  ·  ", parts);

        if (failing > 0) return new(PullRequestMark.Failing, ColorRole.Red, Strings.PrChecksFailing, text);
        if (review > 0) return new(PullRequestMark.Review, ColorRole.Yellow, Strings.PrReviewRequested, text);
        if (running > 0) return new(PullRequestMark.Running, ColorRole.Blue, Strings.PrChecksRunning, text);
        if (passing > 0) return new(PullRequestMark.Passing, ColorRole.Green, Strings.PrChecksPassed, text);
        return new(PullRequestMark.NoChecks, ColorRole.Gray, Strings.PrNoChecks, text);
    }
}
