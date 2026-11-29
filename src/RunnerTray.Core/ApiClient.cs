using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RunnerTray;

/// <summary>
/// The only way RunnerTray talks to the GitHub REST API. It follows GitHub's best practices:
/// - one request at a time (no parallel requests), with a short gap between requests;
/// - conditional requests with ETags, so unchanged data costs no rate limit;
/// - obeys retry-after and x-ratelimit-reset, and backs off exponentially on errors;
/// - refreshes the token once after a 401.
/// Each account has its own client: its own server (github.com or a GitHub Enterprise Server), ETag cache
/// keys, next-page links and rate-limit state.
/// </summary>
public sealed partial class ApiClient : IDisposable
{
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(100);
    private const int MaxAttempts = 4;

    private readonly HttpClient _http;
    private readonly ITokenSource _tokens;
    private readonly ResponseCache _cache;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<DateTimeOffset> _now;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Uri _base;
    private readonly string _cachePrefix;
    private DateTimeOffset _lastRequest = DateTimeOffset.MinValue;

    /// <param name="tokens">Where the token comes from.</param>
    /// <param name="cache">ETag cache of this account.</param>
    /// <param name="handler">For tests: answers instead of the network.</param>
    /// <param name="delay">For tests: waits without waiting.</param>
    /// <param name="now">For tests: the clock.</param>
    /// <param name="host">"github.com" (the default) or the address of a GitHub Enterprise Server.</param>
    public ApiClient(
        ITokenSource tokens,
        ResponseCache cache,
        HttpMessageHandler? handler = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<DateTimeOffset>? now = null,
        string? host = null)
    {
        _tokens = tokens;
        _cache = cache;
        Host = GitHubHosts.IsDotCom(host) ? GitHubHosts.DotCom : host!;
        _base = GitHubHosts.ApiBase(Host);
        _cachePrefix = GitHubHosts.IsDotCom(Host) ? "" : Host + "|";
        _delay = delay ?? ((t, ct) => Task.Delay(t, ct));
        _now = now ?? (() => DateTimeOffset.UtcNow);
        if (handler is null)
        {
            var sockets = HttpHandlers.Create(); // Windows proxy, with sign-in
            sockets.AutomaticDecompression = DecompressionMethods.All;
            sockets.PooledConnectionLifetime = TimeSpan.FromMinutes(15);
            handler = sockets;
        }
        _http = new HttpClient(handler)
        {
            BaseAddress = _base,
            Timeout = TimeSpan.FromSeconds(30),
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"RunnerTray/{typeof(ApiClient).Assembly.GetName().Version?.ToString(3)}");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        _http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    public ITokenSource Tokens => _tokens;

    /// <summary>"github.com" or the GitHub Enterprise Server this client talks to.</summary>
    public string Host { get; }

    /// <summary>The REST API root, for example https://api.github.com/ or https://HOST/api/v3/.</summary>
    public Uri BaseAddress => _base;

    /// <summary>Requests left in the current rate-limit window, as GitHub last reported.</summary>
    public int? RateRemaining { get; private set; }

    public int? RateLimit { get; private set; }

    public DateTimeOffset? RateReset { get; private set; }

    /// <summary>Do not poll more often than this (GitHub's x-poll-interval).</summary>
    public TimeSpan? MinPollInterval { get; private set; }

    /// <summary>Set while GitHub has asked us to wait (the core limit: every request but search).</summary>
    public DateTimeOffset? PausedUntil { get; private set; }

    // ---------- search rate limit ----------
    // The search API has its own, smaller limit (30 a minute, shared with gh and other tools). Its numbers and its
    // pause are kept apart, so a search limit never pauses the run refresh.

    /// <summary>Search requests left in the current window, as GitHub last reported.</summary>
    public int? SearchRateRemaining { get; private set; }

    /// <summary>Search requests allowed per window.</summary>
    public int? SearchRateLimit { get; private set; }

    /// <summary>When the search window starts again.</summary>
    public DateTimeOffset? SearchRateReset { get; private set; }

    /// <summary>Set while GitHub has asked us to wait with search requests. Other requests still go.</summary>
    public DateTimeOffset? SearchPausedUntil { get; private set; }

    /// <summary>True for a search API path, for example "search/issues?q=…".</summary>
    internal static bool IsSearchPath(string path) => path.TrimStart('/').StartsWith("search/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when a response counts against the search limit: GitHub's X-RateLimit-Resource header says
    /// "search", or, without the header, the path is a search path.
    /// </summary>
    private static bool IsSearchResource(HttpResponseMessage r, string path) =>
        Header(r, "x-ratelimit-resource") is { } resource ? resource.Equals("search", StringComparison.OrdinalIgnoreCase) : IsSearchPath(path);

    public long RequestCount { get; private set; }

    public long NotModifiedCount { get; private set; }

    public DateTimeOffset? LastSuccess { get; private set; }

    /// <summary>Forget cached responses, for example after a different account signs in.</summary>
    public void ClearCache() => _cache.Clear();

    /// <summary>GET a path (relative to <see cref="BaseAddress"/>) and return the JSON body.</summary>
    public async Task<JsonDocument> GetJsonAsync(string path, CancellationToken ct)
    {
        var (body, _) = await GetAsync(path, ct);
        return JsonDocument.Parse(body);
    }

    /// <summary>
    /// GET every page of a list. <paramref name="keepGoing"/> sees each page and can stop early.
    /// </summary>
    public async Task<List<JsonDocument>> GetPagesAsync(
        string path, int maxPages, Func<JsonDocument, bool> keepGoing, CancellationToken ct)
    {
        var pages = new List<JsonDocument>();
        string? next = path;
        while (next is not null && pages.Count < maxPages)
        {
            var (body, nextPage) = await GetAsync(next, ct);
            var doc = JsonDocument.Parse(body);
            pages.Add(doc);
            if (!keepGoing(doc))
            {
                break;
            }

            next = nextPage;
        }

        return pages;
    }

    /// <summary>GET with all the rules above. Returns the body and the next page link, if any.</summary>
    public async Task<(string Body, string? NextPage)> GetAsync(string path, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var now = _now();
            var pausedUntil = IsSearchPath(path) ? SearchPausedUntil : PausedUntil;
            if (pausedUntil is { } until && until > now)
            {
                throw new GitHubException(FailureKind.RateLimited, Lang.Format(Strings.ApiRateLimitPaused, until.ToLocalTime()), until);
            }

            var refreshed = false;
            for (var attempt = 1; ; attempt++)
            {
                var wait = _lastRequest + Gap - _now();
                if (wait > TimeSpan.Zero)
                {
                    await _delay(wait, ct);
                }

                var token = await _tokens.GetTokenAsync(ct)
                            ?? throw new GitHubException(FailureKind.SignInRequired, Strings.ApiNotSignedIn);

                var cacheKey = $"{_cachePrefix}{_tokens.Kind}|{path}";
                var cached = _cache.TryGet(cacheKey, out var c) ? c : null;

                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (cached is not null && EntityTagHeaderValue.TryParse(cached.ETag, out var etag))
                {
                    request.Headers.IfNoneMatch.Add(etag);
                }

                HttpResponseMessage response;
                try
                {
                    RequestCount++;
                    response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
                }
                catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
                {
                    _lastRequest = _now();
                    if (attempt < MaxAttempts)
                    {
                        await _delay(Backoff(attempt), ct);
                        continue;
                    }

                    throw new GitHubException(FailureKind.Offline, Strings.ApiOffline, inner: ex);
                }

                using (response)
                {
                    _lastRequest = _now();
                    var search = IsSearchResource(response, path);
                    ReadRateHeaders(response, search);
                    var status = (int)response.StatusCode;

                    if (status == 304 && cached is not null)
                    {
                        NotModifiedCount++;
                        LastSuccess = _now();
                        return (cached.Body, cached.NextPage);
                    }

                    if (response.IsSuccessStatusCode)
                    {
                        var body = await response.Content.ReadAsStringAsync(ct);
                        var next = NextLink(response, _base);
                        if (response.Headers.ETag is { } tag)
                        {
                            _cache.Put(cacheKey, new CachedResponse(tag.ToString(), body, next));
                        }

                        LastSuccess = _now();
                        return (body, next);
                    }

                    var message = await ErrorMessageAsync(response, ct);

                    if (status == 401)
                    {
                        if (!refreshed && await _tokens.TryRefreshAsync(ct))
                        {
                            refreshed = true;
                            Log.Info("GitHub answered 401; token refreshed, trying again.");
                            continue;
                        }

                        throw new GitHubException(FailureKind.SignInRequired, Strings.ApiSignInExpired);
                    }

                    if (IsRateLimited(response, status, message))
                    {
                        var retryAt = RetryTime(response, attempt, search ? SearchRateReset : RateReset);
                        if (retryAt - _now() <= TimeSpan.FromSeconds(10) && attempt < MaxAttempts)
                        {
                            await _delay(retryAt - _now(), ct);
                            continue;
                        }

                        if (search) SearchPausedUntil = retryAt;
                        else PausedUntil = retryAt;
                        Log.Warn($"{(search ? "Search rate" : "Rate")} limited until {retryAt:u}: {message}");
                        throw new GitHubException(FailureKind.RateLimited,
                            Lang.Format(Strings.ApiRateLimitReached, retryAt.ToLocalTime()), retryAt);
                    }

                    if (status >= 500)
                    {
                        if (attempt < MaxAttempts)
                        {
                            await _delay(Backoff(attempt), ct);
                            continue;
                        }

                        throw new GitHubException(FailureKind.ServerError, Lang.Format(Strings.ApiServerError, status));
                    }

                    // Status, message and headers let callers explain access problems (single sign-on, permissions).
                    var (kind, text) = status switch
                    {
                        404 => (FailureKind.NotFound, Lang.Format(Strings.ApiNotFound, path)),
                        403 => (FailureKind.Forbidden, Lang.Format(Strings.ApiNoAccess, message)),
                        _ => (FailureKind.Unexpected, Lang.Format(Strings.ApiAnswered, status, message)),
                    };
                    throw new GitHubException(kind, text) { Status = status, ApiMessage = message, Headers = HeaderMap(response) };
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>1 s, 2 s, 4 s, ... with up to 25% random jitter, at most 60 s.</summary>
    internal static TimeSpan Backoff(int attempt)
    {
        var seconds = Math.Min(60, Math.Pow(2, attempt - 1));
        return TimeSpan.FromSeconds(seconds * (1 + Random.Shared.NextDouble() * 0.25));
    }

    /// <summary>Reads the rate-limit headers into the core numbers, or into the search numbers when <paramref name="search"/>.</summary>
    private void ReadRateHeaders(HttpResponseMessage r, bool search)
    {
        int? remaining = Header(r, "x-ratelimit-remaining") is { } rem && int.TryParse(rem, out var n) ? n : null;
        int? limit = Header(r, "x-ratelimit-limit") is { } lim && int.TryParse(lim, out var l) ? l : null;
        DateTimeOffset? reset = Header(r, "x-ratelimit-reset") is { } res && long.TryParse(res, out var t) ? DateTimeOffset.FromUnixTimeSeconds(t) : null;
        if (Header(r, "x-poll-interval") is { } poll && int.TryParse(poll, out var seconds)) MinPollInterval = TimeSpan.FromSeconds(seconds);
        if (search)
        {
            SearchRateRemaining = remaining ?? SearchRateRemaining;
            SearchRateLimit = limit ?? SearchRateLimit;
            SearchRateReset = reset ?? SearchRateReset;
            if (SearchRateRemaining > 0 && SearchPausedUntil is not null && SearchPausedUntil <= _now()) SearchPausedUntil = null;
            return;
        }

        RateRemaining = remaining ?? RateRemaining;
        RateLimit = limit ?? RateLimit;
        RateReset = reset ?? RateReset;
        if (RateRemaining > 0 && PausedUntil is not null && PausedUntil <= _now()) PausedUntil = null;
    }

    private static bool IsRateLimited(HttpResponseMessage r, int status, string message) =>
        status == 429
        || (status == 403 && (Header(r, "retry-after") is not null
                              || Header(r, "x-ratelimit-remaining") == "0"
                              || message.Contains("rate limit", StringComparison.OrdinalIgnoreCase)));

    private DateTimeOffset RetryTime(HttpResponseMessage r, int attempt, DateTimeOffset? rateReset)
    {
        if (Header(r, "retry-after") is { } ra && int.TryParse(ra, out var seconds))
        {
            return _now().AddSeconds(seconds);
        }

        if (Header(r, "x-ratelimit-remaining") == "0" && rateReset is { } reset && reset > _now())
        {
            return reset.AddSeconds(1);
        }

        // GitHub: otherwise wait at least one minute, longer on repeated errors.
        return _now().AddSeconds(60 * Math.Pow(2, attempt - 1));
    }

    private static Dictionary<string, string> HeaderMap(HttpResponseMessage r) =>
        r.Headers.ToDictionary(h => h.Key, h => string.Join(", ", h.Value), StringComparer.OrdinalIgnoreCase);

    private static string? Header(HttpResponseMessage r, string name) =>
        r.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    [GeneratedRegex("<([^>]+)>;\\s*rel=\"next\"")]
    private static partial Regex NextPattern();

    /// <summary>
    /// The next page from the Link header, as a path relative to <paramref name="root"/>. A link to another server
    /// is not followed (null): the request would send this account's token there.
    /// </summary>
    internal static string? NextLink(HttpResponseMessage r, Uri? root = null)
    {
        var link = Header(r, "link");
        if (link is null) return null;
        var m = NextPattern().Match(link);
        if (!m.Success) return null;
        var url = m.Groups[1].Value;
        var start = (root ?? GitHubHosts.ApiBase(GitHubHosts.DotCom)).AbsoluteUri;
        if (url.StartsWith(start, StringComparison.OrdinalIgnoreCase))
        {
            return url[start.Length..];
        }

        Log.Warn("GitHub sent a next-page link to another address; it is not followed.");
        return null;
    }

    private static async Task<string> ErrorMessageAsync(HttpResponseMessage r, CancellationToken ct)
    {
        try
        {
            var text = await r.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
        }
        catch (JsonException)
        {
            return r.ReasonPhrase ?? "";
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        _gate.Dispose();
    }
}
