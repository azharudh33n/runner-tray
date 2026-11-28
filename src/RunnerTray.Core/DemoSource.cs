namespace RunnerTray;

/// <summary>
/// Made-up data for screenshots and for trying the app without a GitHub account.
/// All names are fictional. Two accounts: "northwind-labs" on github.com and "contoso" on a GitHub Enterprise Server.
/// </summary>
public sealed class DemoSource : IDataSource
{
    /// <summary>The GitHub Enterprise Server of the second demo account (a reserved .example name).</summary>
    public const string EnterpriseHost = "ghes.contoso.example";

    private readonly DateTimeOffset _now = DateTimeOffset.Now;
    private readonly bool _enterprise;

    /// <param name="enterprise">True: the "contoso" account on <see cref="EnterpriseHost"/>. False: "northwind-labs" on github.com.</param>
    public DemoSource(bool enterprise = false)
    {
        _enterprise = enterprise;
    }

    /// <summary>The demo accounts, in the order of the panel sections.</summary>
    public static List<AccountConfig> Accounts() => new()
    {
        new AccountConfig { Id = AccountConfig.DefaultId, Name = "Personal", Owner = "northwind-labs" },
        new AccountConfig { Id = "demo-work", Name = "Work", Host = EnterpriseHost, Owner = "contoso" },
    };

    public Task<Snapshot> FetchAsync(CancellationToken ct)
    {
        if (_enterprise)
        {
            return Task.FromResult(Enterprise());
        }

        var runs = new List<RunInfo>
        {
            Run(1, "storefront-web", "CI", "main", "push", "priya-k", RunState.Running, 3, "Add saved carts to checkout"),
            Run(2, "payments-api", "Integration tests", "feat/refund-webhooks", "pull_request", "m-santos", RunState.Running, 1, "Send refund events to merchant webhooks"),
            Run(3, "search-service", "Build image", "main", "push", "jlee", RunState.Queued, 14, "Bump base image to Debian 13"), // waits for a runner: shows runner health
            Run(4, "atlas-mobile", "Android release", "release/3.2", "push", "jlee", RunState.Failure, 12, "Release 3.2.0"),
            Run(5, "storefront-web", "Preview deploy", "feat/checkout-v2", "pull_request", "priya-k", RunState.Success, 26, "Checkout v2: new address form"),
            Run(6, "infra-terraform", "Plan", "main", "push", "release-bot", RunState.Success, 41, "Raise the build cache bucket size"),
            Run(7, "docs-portal", "Link check", "main", "schedule", "github-actions", RunState.Success, 75, "Nightly link check"),
            Run(8, "payments-api", "CodeQL", "main", "push", "m-santos", RunState.Cancelled, 130, "Fix rounding in currency conversion"),
            Run(9, "design-tokens", "Publish", "main", "workflow_dispatch", "a-okafor", RunState.Success, 190, "Publish tokens 4.1.0"),
            Run(10, "atlas-mobile", "Unit tests", "main", "push", "jlee", RunState.Success, 260, "Cache map tiles on first launch"),
        };

        var runners = new List<RunnerInfo>
        {
            new("build-01", true, true, new[] { "linux-large", "docker" }),
            new("build-02", true, true, new[] { "linux-large", "docker" }),
            new("build-03", true, false, new[] { "linux-large", "docker" }),
            new("build-04", true, false, new[] { "linux-large", "docker" }),
            new("gpu-01", true, false, new[] { "gpu", "cuda-12" }),
            new("mac-mini-01", false, false, new[] { "xcode-16" }), // offline: shows runner health
        };

        // Older runs that are not listed but teach the estimates and "who broke it".
        var history = new List<RunInfo>
        {
            // storefront-web CI usually takes 7 minutes: run 1 has about 4 minutes left.
            Done(101, "storefront-web", "CI", "main", "priya-k", RunState.Success, 95, 7, "Fix tax rounding on gift cards"),
            Done(102, "storefront-web", "CI", "main", "jlee", RunState.Success, 160, 6, "Lazy-load product images"),
            Done(103, "storefront-web", "CI", "main", "priya-k", RunState.Success, 230, 8, "Upgrade to Node 22"),
            Done(104, "payments-api", "Integration tests", "feat/refund-webhooks", "m-santos", RunState.Success, 60, 12, "Add refund webhook schema"),
            Done(105, "payments-api", "Integration tests", "feat/refund-webhooks", "m-santos", RunState.Success, 300, 11, "Start refund webhooks"),

            // Android release passed, then m-santos's change broke it; run 4 still fails.
            Done(106, "atlas-mobile", "Android release", "release/3.2", "a-okafor", RunState.Success, 240, 15, "Prepare 3.2 release notes"),
            Done(107, "atlas-mobile", "Android release", "release/3.2", "m-santos", RunState.Failure, 150, 9, "Bump Android Gradle plugin to 8.8"),
        };

        var insights = RunInsights.Empty.Learn(runs.Concat(history));
        return Task.FromResult(new Snapshot("northwind-labs", true, runs, runners, null, _now) { Insights = insights });
    }

    /// <summary>The work account on the GitHub Enterprise Server: a few runs, one of them failing.</summary>
    private Snapshot Enterprise()
    {
        RunInfo Run(long id, string repo, string wf, string actor, RunState state, int minutesAgo, string message)
        {
            var created = _now.AddMinutes(-minutesAgo);
            return new RunInfo(id, repo, wf, "main", "push", actor, state, created,
                state is RunState.Running ? _now : created.AddMinutes(6),
                $"https://{EnterpriseHost}/contoso/{repo}/actions/runs/{id}")
            {
                Message = message,
                Status = state == RunState.Running ? "in_progress" : "completed",
            };
        }

        var runs = new List<RunInfo>
        {
            Run(501, "billing-core", "Build and test", "r-ahmed", RunState.Failure, 9, "Use the new tax tables"),
            Run(502, "intranet-portal", "Deploy", "l-chen", RunState.Running, 2, "Add the holiday calendar"),
            Run(503, "billing-core", "CodeQL", "r-ahmed", RunState.Success, 48, "Use the new tax tables"),
        };
        return new Snapshot("contoso", true, runs, Array.Empty<RunnerInfo>(), null, _now)
        {
            Insights = RunInsights.Empty.Learn(runs),
            Host = EnterpriseHost,
        };
    }

    public Task<IReadOnlyList<LocalJob>> FetchLocalAsync(CancellationToken ct)
    {
        if (_enterprise)
        {
            return Task.FromResult<IReadOnlyList<LocalJob>>(Array.Empty<LocalJob>()); // runners on this PC are shown once
        }

        IReadOnlyList<LocalJob> jobs = new List<LocalJob>
        {
            new("build-01", "storefront-web", "Build and test (Node 22)", _now.AddMinutes(-3).AddSeconds(-12)),
            new("build-02", "payments-api", "Integration tests (Postgres 17)", _now.AddMinutes(-1).AddSeconds(-40)),
            new("build-03", null, null, null),
            new("build-04", null, null, null),
        };
        return Task.FromResult(jobs);
    }

    public Task<JobsResult> FetchJobsAsync(RunInfo run, CancellationToken ct)
    {
        JobInfo Job(int n, string name, RunState state, string failedStep = "", bool skipped = false) =>
            new(run.Id * 100 + n, name, state, skipped, failedStep, $"{run.Url}/job/{run.Id * 100 + n}");

        var jobs = run.State switch
        {
            RunState.Failure => new[]
            {
                Job(1, "Lint", RunState.Success),
                Job(2, "Build APK", RunState.Success),
                Job(3, "Unit tests", RunState.Failure, "Run Gradle unit tests"),
                Job(4, "Sign and upload", RunState.Other, skipped: true),
            },
            RunState.Running => new[]
            {
                Job(1, "Build", RunState.Success),
                Job(2, "Test (Node 22)", RunState.Running),
                Job(3, "Deploy preview", RunState.Queued),
            },
            RunState.Queued => new[] { Job(1, "Build image", RunState.Queued) with { Labels = new[] { "self-hosted", "linux", "arm64", "linux-arm64" } } },
            RunState.Cancelled => new[] { Job(1, "Analyze (javascript)", RunState.Cancelled) },
            _ => new[] { Job(1, "Build", RunState.Success), Job(2, "Test", RunState.Success) },
        };
        return Task.FromResult(new JobsResult(jobs, null));
    }

    /// <summary>Three made-up pull requests: one with a failing check, one with checks running, one that waits for a review.</summary>
    public PullRequestResult PullRequests()
    {
        PullRequestInfo Pr(string repo, int number, string title, string author, bool review, ChecksState checks, int minutesAgo, string failing = "") =>
            new($"northwind-labs/{repo}", number, title, $"https://github.com/northwind-labs/{repo}/pull/{number}", author, false, review, checks,
                failing, failing.Length == 0 ? "" : $"https://github.com/northwind-labs/{repo}/runs/{number}0001", _now.AddMinutes(-minutesAgo))
            {
                ChecksKnown = !review,
            };

        var list = new List<PullRequestInfo>
        {
            Pr("payments-api", 482, "Send refund events to merchant webhooks", "octo-dev", false, ChecksState.Failing, 6, "Integration tests (Postgres 17)"),
            Pr("storefront-web", 1290, "Checkout v2: new address form", "octo-dev", false, ChecksState.Running, 2),
            Pr("atlas-mobile", 377, "Cache map tiles on first launch", "jlee", true, ChecksState.None, 35),
        };
        return new PullRequestResult(PullRequestSource.Order(list), null);
    }

    private RunInfo Done(long id, string repo, string wf, string branch, string actor, RunState state, int minutesAgo, int minutes, string message)
    {
        var created = _now.AddMinutes(-minutesAgo);
        return new RunInfo(id, repo, wf, branch, "push", actor, state, created, created.AddMinutes(minutes),
            $"https://github.com/northwind-labs/{repo}/actions/runs/{id}")
        {
            Message = message,
        };
    }

    private RunInfo Run(long id, string repo, string wf, string branch, string ev, string actor, RunState state, int minutesAgo, string message)
    {
        var created = _now.AddMinutes(-minutesAgo).AddSeconds(-20);
        return new RunInfo(id, repo, wf, branch, ev, actor, state, created,
            state is RunState.Running or RunState.Queued ? _now : created.AddMinutes(4),
            $"https://github.com/northwind-labs/{repo}/actions/runs/{id}")
        {
            Message = message,
            Status = state switch { RunState.Queued => "queued", RunState.Running => "in_progress", _ => "completed" },
            Number = 1200 + id,
        };
    }
}
