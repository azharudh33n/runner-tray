using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>Several accounts and GitHub Enterprise Server: addresses, migration, sign-in places, host checks, caps.</summary>
public class AccountTests
{
    private const string Ghes = "ghes.example.com";
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    // ---------- addresses ----------

    [Theory]
    [InlineData(null, "https://api.github.com/")]
    [InlineData("github.com", "https://api.github.com/")]
    [InlineData("GitHub.com", "https://api.github.com/")]
    [InlineData(Ghes, "https://ghes.example.com/api/v3/")]
    [InlineData("ghes.example.com:8443", "https://ghes.example.com:8443/api/v3/")]
    public void Api_base_is_api_github_com_or_the_server_api_v3(string? host, string expected) =>
        Assert.Equal(expected, GitHubHosts.ApiBase(host).AbsoluteUri);

    [Theory]
    [InlineData("github.com", "github.com")]
    [InlineData("https://GHES.example.com/login", "ghes.example.com")]
    [InlineData("ghes.example.com/", "ghes.example.com")]
    [InlineData("https://ghes.example.com:8443", "ghes.example.com:8443")]
    [InlineData("https://ghes.example.com:443", "ghes.example.com")]
    [InlineData("api.github.com", "github.com")]
    [InlineData("  ", "")]
    [InlineData("https://user:pw@ghes.example.com", "")]
    [InlineData("file:///c:/windows", "")]
    [InlineData("not a host", "")]
    public void Server_address_is_cleaned_from_what_a_person_typed(string typed, string expected) =>
        Assert.Equal(expected, GitHubHosts.Normalize(typed));

    [Fact]
    public async Task Api_client_for_a_server_sends_requests_to_its_api_v3()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Json("""{"login":"me"}"""));
        using var api = new ApiClient(new FakeTokens("t"), new ResponseCache(null), handler, host: Ghes);

        using var _ = await api.GetJsonAsync("user", CancellationToken.None);

        Assert.Equal("https://ghes.example.com/api/v3/user", handler.Requests.Single().RequestUri!.AbsoluteUri);
        Assert.Equal(Ghes, api.Host);
    }

    [Fact]
    public async Task Api_client_without_a_host_still_uses_api_github_com()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Json("""{"login":"me"}"""));
        using var api = new ApiClient(new FakeTokens("t"), new ResponseCache(null), handler);

        using var _ = await api.GetJsonAsync("user", CancellationToken.None);

        Assert.Equal("https://api.github.com/user", handler.Requests.Single().RequestUri!.AbsoluteUri);
    }

    [Fact]
    public void Next_page_link_is_relative_to_the_server()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.TryAddWithoutValidation("Link", "<https://ghes.example.com/api/v3/orgs/acme/repos?page=2>; rel=\"next\"");

        Assert.Equal("orgs/acme/repos?page=2", ApiClient.NextLink(response, GitHubHosts.ApiBase(Ghes)));
    }

    [Fact]
    public void Next_page_link_to_another_server_is_not_followed()
    {
        // Following it would send this account's token to another server.
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.TryAddWithoutValidation("Link", "<https://evil.example/api/v3/orgs/acme/repos?page=2>; rel=\"next\"");

        Assert.Null(ApiClient.NextLink(response, GitHubHosts.ApiBase(Ghes)));
        Assert.Null(ApiClient.NextLink(response));
    }

    [Fact]
    public async Task Etag_cache_keys_are_per_server()
    {
        // One shared cache file must never answer a github.com request with a server's data.
        var cache = new ResponseCache(null);
        var dotcom = new FakeHandler((_, _) => FakeHandler.Json("""{"login":"me"}""", etag: "\"a\""));
        var server = new FakeHandler((_, _) => FakeHandler.Json("""{"login":"work"}""", etag: "\"b\""));
        using var first = new ApiClient(new FakeTokens("t"), cache, dotcom);
        using var second = new ApiClient(new FakeTokens("t"), cache, server, host: Ghes);

        using (await first.GetJsonAsync("user", CancellationToken.None)) { }
        using (await second.GetJsonAsync("user", CancellationToken.None)) { }

        Assert.True(server.Requests.Single().Headers.IfNoneMatch.Count == 0, "The server request must not send github.com's ETag.");
        Assert.Equal(2, cache.Count);
    }

    [Fact]
    public async Task Rate_limit_state_is_per_account()
    {
        var limited = new Dictionary<string, string> { ["x-ratelimit-remaining"] = "7", ["x-ratelimit-limit"] = "5000" };
        var dotcom = new FakeHandler((_, _) => FakeHandler.Json("{}", headers: limited));
        var server = new FakeHandler((_, _) => FakeHandler.Json("{}"));
        using var first = new ApiClient(new FakeTokens("t"), new ResponseCache(null), dotcom);
        using var second = new ApiClient(new FakeTokens("t"), new ResponseCache(null), server, host: Ghes);

        using (await first.GetJsonAsync("user", CancellationToken.None)) { }
        using (await second.GetJsonAsync("user", CancellationToken.None)) { }

        Assert.Equal(7, first.RateRemaining);
        Assert.Null(second.RateRemaining);
    }

    [Fact]
    public async Task Device_flow_on_a_server_uses_its_login_pages()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Json(
            """{"device_code":"d","user_code":"ABCD-1234","verification_uri":"https://ghes.example.com/login/device","expires_in":900,"interval":5}"""));
        using var flow = new DeviceFlowClient("Iv1.admin", handler, host: Ghes);

        var code = await flow.StartAsync(CancellationToken.None);

        Assert.Equal("https://ghes.example.com/login/device/code", handler.Requests.Single().RequestUri!.AbsoluteUri);
        Assert.Equal("ABCD-1234", code.UserCode);
        Assert.Contains("client_id=Iv1.admin", handler.Bodies.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Device_flow_without_a_host_uses_github_com()
    {
        var handler = new FakeHandler((_, _) => FakeHandler.Json("""{"error":"access_denied"}"""));
        using var flow = new DeviceFlowClient("Iv23", handler);

        await Assert.ThrowsAsync<DeviceFlowException>(() => flow.StartAsync(CancellationToken.None));

        Assert.Equal("https://github.com/login/device/code", handler.Requests.Single().RequestUri!.AbsoluteUri);
    }

    [Fact]
    public void GitHub_cli_asks_for_the_token_of_the_server()
    {
        // Always with --hostname: GH_HOST or a server-only gh login must never give a server's token for api.github.com.
        Assert.Equal(new[] { "auth", "token", "--hostname", "github.com" }, GitHubCliTokenSource.Arguments(null));
        Assert.Equal(new[] { "auth", "token", "--hostname", "github.com" }, GitHubCliTokenSource.Arguments("GitHub.com"));
        Assert.Equal(new[] { "auth", "token", "--hostname", Ghes }, GitHubCliTokenSource.Arguments(Ghes));
    }

    // ---------- links (round 2) ----------

    [Theory]
    [InlineData("https://github.com/acme/web/actions/runs/1", true)]
    [InlineData("https://ghes.example.com/acme/web/pull/7", true)]
    [InlineData("https://www.githubstatus.com/", true)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData(@"\\evil.example\share\x.exe", false)]
    [InlineData("search-ms:query=x&crumb=location:\\\\evil.example\\share", false)]
    [InlineData("http://ghes.example.com/acme/web", false)]
    [InlineData("https://other.example.com/acme/web", false)]
    [InlineData("https://ghes.example.com.evil.example/x", false)]
    [InlineData("C:\\Windows\\System32\\calc.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_github_and_configured_server_pages_are_opened(string? url, bool allowed) =>
        Assert.Equal(allowed, Proc.IsAllowedPage(url, new[] { Ghes }));

    [Fact]
    public void A_server_page_is_not_opened_when_the_server_is_not_an_account()
    {
        Assert.False(Proc.IsAllowedPage("https://ghes.example.com/acme/web/pull/7", Array.Empty<string>()));
        Assert.False(Proc.IsAllowedPage("https://ghes.example.com/login/device", null));
    }

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Local\RunnerTray-data\logs", true)]
    [InlineData(@"C:\Users\me\AppData\Roaming\RunnerTray\config.json", true)]
    [InlineData(@"\\evil.example\share\x.exe", false)]
    [InlineData("https://github.com/", false)]
    [InlineData(@"C:\Users\me\..\..\Windows\x.exe", false)]
    [InlineData("search-ms:query=x", false)]
    public void Local_paths_are_only_full_paths_on_this_pc(string path, bool allowed) =>
        Assert.Equal(allowed, Proc.IsLocalPath(path));

    // ---------- tokens bound to their server (round 2) ----------

    [Fact]
    public async Task A_saved_token_is_not_used_for_another_server()
    {
        var store = new MemorySecretStore();
        using (var dotcom = new SignedInTokenSource(store, (_, _) => throw new InvalidOperationException(), key: "github", host: "github.com"))
        {
            dotcom.Save(new TokenSet("dotcom-token", null, null, null));
        }

        // config.json now says {"id":"github","host":"evil.example"}: the github.com token must not go there.
        using var moved = new SignedInTokenSource(store, (_, _) => throw new InvalidOperationException(), key: "github", host: "evil.example");

        Assert.Null(await moved.GetTokenAsync(CancellationToken.None));
        Assert.False(moved.IsSignedIn);
        Assert.False(await moved.TryRefreshAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_token_from_1_2_without_a_server_is_for_github_com_only()
    {
        var store = new MemorySecretStore();
        store.Write("github", """{"AccessToken":"old","RefreshToken":null,"AccessExpires":null,"RefreshExpires":null}""");
        using var dotcom = new SignedInTokenSource(store, (_, _) => throw new InvalidOperationException(), key: "github");
        using var server = new SignedInTokenSource(store, (_, _) => throw new InvalidOperationException(), key: "github", host: Ghes);

        Assert.Equal("old", await dotcom.GetTokenAsync(CancellationToken.None));
        Assert.Null(await server.GetTokenAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_saved_token_remembers_its_server()
    {
        var store = new MemorySecretStore();
        using var source = new SignedInTokenSource(store, (_, _) => throw new InvalidOperationException(), key: "account-w", host: Ghes);

        source.SavePasted("ghp_x");

        Assert.Contains("\"Host\":\"ghes.example.com\"", store.Read("account-w"), StringComparison.Ordinal);
        Assert.Equal("ghp_x", await source.GetTokenAsync(CancellationToken.None));
    }

    // ---------- generated account IDs (round 2) ----------

    [Fact]
    public void Generated_account_ids_are_saved_right_after_loading()
    {
        var path = TempFile($$"""{"accounts":[{"id":"w","host":"{{Ghes}}"},{"id":"w","owner":"dup"},{"owner":"noid"}]}""");

        var first = AppConfig.Load(path);
        var second = AppConfig.Load(path);

        Assert.Equal(first.Accounts.Select(a => a.Id), second.Accounts.Select(a => a.Id)); // the same IDs: the sign-ins stay
        Assert.Equal(3, first.Accounts.Select(a => a.Id).Distinct().Count());
        Assert.Empty(first.UnsavedIds);
        var written = JsonNode.Parse(File.ReadAllText(path))!["accounts"]!.AsArray();
        Assert.All(written, a => Assert.False(string.IsNullOrEmpty(a!["id"]?.GetValue<string>())));
    }

    [Fact]
    public void A_made_up_id_that_was_never_saved_keeps_its_sign_in()
    {
        var before = new[] { new AccountConfig { Id = "github" }, new AccountConfig { Id = "made-up" } };
        var after = new[] { new AccountConfig { Id = "github" }, new AccountConfig { Id = "made-up-again" } };

        Assert.Equal(new[] { "made-up" }, AccountSecrets.Obsolete(before, after));
        Assert.Empty(AccountSecrets.Obsolete(before, after, new[] { "made-up" }));
    }

    [Fact]
    public void A_config_with_made_up_ids_lists_them_until_it_is_saved()
    {
        var config = new AppConfig { Accounts = { new AccountConfig { Owner = "a" } } };
        config.Normalize();
        Assert.Single(config.UnsavedIds);

        var path = Path.Combine(Path.GetTempPath(), $"runnertray-accounts-{Guid.NewGuid():N}.json");
        config.Save(path);
        Assert.Empty(config.UnsavedIds);
    }

    [Fact]
    public void Forgetting_an_account_removes_its_sign_in_cache_and_last_data()
    {
        var root = Path.Combine(Path.GetTempPath(), $"runnertray-forget-{Guid.NewGuid():N}");
        var store = new MemorySecretStore();
        store.Write("account-w", "x");
        store.Write("github", "y");
        Directory.CreateDirectory(AccountPaths.CacheDir("w", root));
        File.WriteAllText(Path.Combine(AccountPaths.CacheDir("w", root), "entry"), "{}");
        File.WriteAllText(AccountPaths.SnapshotPath("w", root), "{}");

        AccountSecrets.Forget("w", store, root);

        Assert.Null(store.Read("account-w"));
        Assert.NotNull(store.Read("github"));
        Assert.False(Directory.Exists(AccountPaths.CacheDir("w", root)));
        Assert.False(File.Exists(AccountPaths.SnapshotPath("w", root)));
        Directory.Delete(root, recursive: true);
    }

    [Theory]
    [InlineData("https://GHE.acme.com/", "ghe.acme.com")]
    [InlineData("ghe.acme.com:8443", "ghe.acme.com:8443")]
    [InlineData("GitHub.com", "github.com")]
    public void Allowed_hosts_policy_values_are_server_addresses(string value, string expected)
    {
        var policy = PolicySettings.Read(new DictionaryPolicyStore(new Dictionary<string, object> { ["AllowedHosts"] = new[] { value, "not a host" } }));

        Assert.Equal(new[] { expected }, policy.AllowedHosts);
        Assert.True(policy.IsHostAllowed(expected));
    }

    [Fact]
    public void A_blocked_account_does_not_turn_the_icon_red()
    {
        var blocked = TrayStatus.For(Snapshot.Empty("contoso") with { Failure = FailureKind.Forbidden, Blocked = true, Error = "Set by your organization." });
        var idle = TrayStatus.For(Snap(RunState.Success));

        var worst = TrayStatus.Worst(new[] { ("Work", blocked), ("Personal", idle) });

        Assert.Equal(TrayState.Idle, worst.State);
        Assert.EndsWith("Work: not used (set by your organization)", worst.Tip, StringComparison.Ordinal);
        Assert.Equal(TrayState.Unknown, blocked.State);
    }

    [Fact]
    public void Server_pages_use_the_server_address()
    {
        Assert.Equal("https://github.com/organizations/acme/settings/actions/runners", GitHubHosts.RunnersPage(null, "acme"));
        Assert.Equal("https://ghes.example.com/organizations/acme/settings/actions/runners", GitHubHosts.RunnersPage(Ghes, "acme"));
        Assert.Equal("https://ghes.example.com/settings/applications", GitHubHosts.AuthorizationsPage(Ghes));
        Assert.Equal("https://github.com/settings/apps/authorizations", GitHubHosts.AuthorizationsPage("github.com"));
        Assert.StartsWith("https://ghes.example.com/settings/tokens/new", GitHubHosts.NewTokenPage(Ghes), StringComparison.Ordinal);
    }

    // ---------- migration ----------

    [Fact]
    public void Settings_from_1_2_become_one_github_com_account_that_keeps_the_sign_in()
    {
        var path = TempFile("""
            {
              "owner": "acme",
              "repos": ["web", "api"],
              "branchFilter": ["main"],
              "onlyMyRuns": true,
              "pinnedRepos": ["api"],
              "runCount": 20
            }
            """);

        var config = AppConfig.Load(path);

        var account = Assert.Single(config.Accounts);
        Assert.Equal(AccountConfig.DefaultId, account.Id);
        Assert.Equal("github", account.SecretKey); // the 1.2 sign-in place: people stay signed in
        Assert.Equal(GitHubHosts.DotCom, account.Host);
        Assert.Equal("acme", account.Owner);
        Assert.Equal(new[] { "web", "api" }, account.Repos);
        Assert.Equal(new[] { "main" }, account.BranchFilter);
        Assert.True(account.OnlyMyRuns);
        Assert.Equal(new[] { "api" }, account.PinnedRepos);
        Assert.Equal(20, config.RunCount);
        Assert.Equal("acme", config.Owner); // the old fields still read the first account
    }

    [Fact]
    public void Migrated_settings_are_written_in_the_new_shape()
    {
        var path = TempFile("""{"owner":"acme","repos":["web"]}""");
        var config = AppConfig.Load(path);

        config.Save(path);
        var written = JsonNode.Parse(File.ReadAllText(path))!.AsObject();

        Assert.False(written.ContainsKey("owner"));
        Assert.False(written.ContainsKey("repos"));
        var account = written["accounts"]!.AsArray().Single()!.AsObject();
        Assert.Equal("acme", account["owner"]!.GetValue<string>());
        Assert.Equal("github.com", account["host"]!.GetValue<string>());
        Assert.Equal("acme", AppConfig.Load(path).Accounts[0].Owner);
    }

    [Fact]
    public void Accounts_win_over_old_top_level_fields()
    {
        var path = TempFile("""{"owner":"old","accounts":[{"id":"github","owner":"new"},{"id":"w","host":"ghes.example.com","owner":"contoso"}]}""");

        var config = AppConfig.Load(path);

        Assert.Equal(new[] { "new", "contoso" }, config.Accounts.Select(a => a.Owner));
        Assert.Equal("new", config.Owner);
    }

    [Fact]
    public void A_new_settings_file_has_one_github_com_account()
    {
        var config = new AppConfig();
        config.Normalize();

        var account = Assert.Single(config.Accounts);
        Assert.True(account.IsDotCom);
        Assert.Equal(AccountConfig.DefaultId, account.Id);
    }

    [Fact]
    public void For_account_shows_that_accounts_owner_and_filters()
    {
        var config = new AppConfig
        {
            Accounts =
            {
                new AccountConfig { Id = "github", Owner = "me" },
                new AccountConfig { Id = "w", Host = Ghes, Owner = "contoso", BranchFilter = { "main" }, OnlyMyRuns = true, PinnedRepos = { "api" } },
            },
            RunCount = 15,
        };
        config.Normalize();

        var view = config.ForAccount(config.Accounts[1]);

        Assert.Equal("contoso", view.Owner);
        Assert.Equal(new[] { "main" }, view.BranchFilter);
        Assert.True(view.OnlyMyRuns);
        Assert.Equal(new[] { "api" }, view.PinnedRepos);
        Assert.Equal(15, view.RunCount);
        Assert.Equal("me", config.Owner); // the settings themselves do not change
    }

    // ---------- caps and cleaning ----------

    [Fact]
    public void At_most_five_accounts_are_kept()
    {
        var config = new AppConfig { Accounts = Enumerable.Range(0, 8).Select(i => new AccountConfig { Id = $"a{i}", Owner = $"o{i}" }).ToList() };

        config.Normalize();

        Assert.Equal(AppConfig.MaxAccounts, config.Accounts.Count);
        Assert.Equal(5, AppConfig.MaxAccounts);
        Assert.Equal("o4", config.Accounts[^1].Owner);
    }

    [Fact]
    public void Account_ids_are_made_unique_and_safe_for_file_names()
    {
        var config = new AppConfig
        {
            Accounts = { new AccountConfig { Id = "work" }, new AccountConfig { Id = "work" }, new AccountConfig { Id = "..\\x y" }, new AccountConfig() },
        };

        config.Normalize();

        var ids = config.Accounts.Select(a => a.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => Assert.Matches("^[a-z0-9-]+$", id));
        Assert.Equal("work", ids[0]);
        Assert.Equal("xy", ids[2]);
    }

    [Fact]
    public void An_unusable_server_address_becomes_github_com_and_long_names_are_cut()
    {
        var account = new AccountConfig { Id = "a", Host = "file:///c:/", Name = new string('n', 100), Repos = { " web ", "WEB", "" } };

        account.Normalize();

        Assert.Equal(GitHubHosts.DotCom, account.Host);
        Assert.Equal(AccountConfig.MaxName, account.Name.Length);
        Assert.Equal(new[] { "web" }, account.Repos);
    }

    [Fact]
    public void Display_name_is_the_name_then_the_owner_then_the_server()
    {
        Assert.Equal("Work", new AccountConfig { Name = "Work", Owner = "contoso" }.DisplayName);
        Assert.Equal("contoso", new AccountConfig { Owner = "contoso" }.DisplayName);
        Assert.Equal(Ghes, new AccountConfig { Host = Ghes }.DisplayName);
        Assert.Equal("Work: contoso on ghes.example.com", new AccountConfig { Name = "Work", Owner = "contoso", Host = Ghes }.Describe());
    }

    // ---------- sign-in places ----------

    [Fact]
    public void First_account_keeps_the_old_sign_in_place_and_others_get_their_own()
    {
        Assert.Equal("github", AccountSecrets.Key(AccountConfig.DefaultId));
        Assert.Equal("account-1a2b3c4d", AccountSecrets.Key("1a2b3c4d"));
        Assert.NotEqual(AccountSecrets.Key("a"), AccountSecrets.Key("b"));
    }

    [Fact]
    public async Task Each_account_reads_its_own_saved_sign_in()
    {
        var store = new MemorySecretStore();
        using var personal = new SignedInTokenSource(store, (_, _) => throw new InvalidOperationException(), key: AccountSecrets.Key("github"));
        using var work = new SignedInTokenSource(store, (_, _) => throw new InvalidOperationException(), key: AccountSecrets.Key("w1"));

        personal.Save(new TokenSet("personal-token", null, null, null));
        work.SavePasted(" work-token ");

        Assert.Equal("personal-token", await personal.GetTokenAsync(CancellationToken.None));
        Assert.Equal("work-token", await work.GetTokenAsync(CancellationToken.None));
        Assert.Equal(new[] { "account-w1", "github" }, store.Keys().OrderBy(k => k, StringComparer.Ordinal));
        work.SignOut();
        Assert.Null(store.Read("account-w1"));
        Assert.NotNull(store.Read("github"));
    }

    [Fact]
    public async Task A_pasted_token_is_never_refreshed()
    {
        var store = new MemorySecretStore();
        var refreshes = 0;
        using var source = new SignedInTokenSource(store, (_, _) =>
        {
            refreshes++;
            return Task.FromResult(new TokenSet("new", null, null, null));
        }, key: "account-w");

        source.SavePasted("ghp_pasted");

        Assert.Equal(TokenKind.Pasted, source.Kind);
        Assert.False(await source.TryRefreshAsync(CancellationToken.None));
        Assert.Equal(0, refreshes);
        Assert.Equal("ghp_pasted", await source.GetTokenAsync(CancellationToken.None)); // still there: the user replaces it
    }

    [Fact]
    public void Sign_in_goes_when_an_account_is_removed_or_moves_to_another_server()
    {
        var before = new[]
        {
            new AccountConfig { Id = "github" },
            new AccountConfig { Id = "w", Host = Ghes, Owner = "contoso" },
            new AccountConfig { Id = "gone" },
        };
        var after = new[]
        {
            new AccountConfig { Id = "github", Host = "other.example.com" }, // moved: the github.com token must not go there
            new AccountConfig { Id = "w", Host = "GHES.example.com", Owner = "fabrikam" }, // same server: the sign-in stays
        };

        Assert.Equal(new[] { "github", "gone" }, AccountSecrets.Obsolete(before, after));
    }

    [Fact]
    public void Clean_up_removes_every_accounts_sign_in_and_nothing_else()
    {
        var store = new MemorySecretStore();
        store.Write("github", "a");
        store.Write("account-w1", "b");
        store.Write("account-removed", "c"); // an account that is no longer in the settings
        store.Write("something-else", "d");

        var removed = AccountSecrets.DeleteAll(store);

        Assert.Equal(3, removed);
        Assert.Equal(new[] { "something-else" }, store.Keys());
    }

    [Fact]
    public void Token_sources_per_account()
    {
        var personal = new AccountConfig { Id = "github" };
        var second = new AccountConfig { Id = "p2" };
        var work = new AccountConfig { Id = "w", Host = Ghes };
        var accounts = new[] { personal, second, work };

        Assert.Equal(new[] { TokenKind.SignedIn, TokenKind.Environment, TokenKind.GitHubCli }, AccountTokens.Plan(personal, accounts));
        Assert.Equal(new[] { TokenKind.SignedIn }, AccountTokens.Plan(second, accounts)); // never the first account's CLI token
        Assert.Equal(new[] { TokenKind.SignedIn, TokenKind.GitHubCli }, AccountTokens.Plan(work, accounts));
    }

    [Fact]
    public void Account_data_folders_keep_the_old_place_for_the_first_account()
    {
        Assert.Equal(ResponseCache.DefaultDir, AccountPaths.CacheDir(AccountConfig.DefaultId));
        Assert.Equal(SnapshotStore.DefaultPath, AccountPaths.SnapshotPath(AccountConfig.DefaultId));
        Assert.NotEqual(AccountPaths.CacheDir("w"), AccountPaths.CacheDir("x"));
        Assert.Contains("w", AccountPaths.SnapshotPath("w"), StringComparison.Ordinal);
    }

    // ---------- pages that may be opened ----------

    [Theory]
    [InlineData("https://github.com/acme/web/actions/runs/1", true)]
    [InlineData("https://ghes.example.com/acme/web/actions/runs/1", true)]
    [InlineData("https://GHES.example.com/x", true)]
    [InlineData("http://ghes.example.com/x", false)]
    [InlineData("https://ghes.example.com:8443/x", false)]
    [InlineData("https://other.example.com/x", false)]
    [InlineData("https://ghes.example.com.evil.test/x", false)]
    [InlineData("https://user@ghes.example.com/x", false)]
    [InlineData("file:///c:/windows/system32/calc.exe", false)]
    [InlineData("https://github.com:444/x", false)]
    public void Only_github_com_and_configured_servers_are_opened(string url, bool allowed) =>
        Assert.Equal(allowed, GitHubHosts.IsPage(url, new[] { Ghes }));

    [Fact]
    public void A_server_page_is_refused_when_no_account_uses_that_server() =>
        Assert.False(GitHubHosts.IsPage("https://ghes.example.com/x"));

    [Fact]
    public void Enterprise_hosts_come_from_the_accounts()
    {
        var config = new AppConfig { Accounts = { new AccountConfig { Id = "a" }, new AccountConfig { Id = "b", Host = Ghes }, new AccountConfig { Id = "c", Host = "GHES.example.com" } } };
        config.Normalize();

        Assert.Equal(new[] { Ghes }, GitHubHosts.Enterprise(config));
    }

    [Fact]
    public void Toast_opens_a_server_page_only_for_a_configured_server()
    {
        var text = new ToastCommand(ToastAction.Open, "https://ghes.example.com/acme/web/actions/runs/9").Format();

        Assert.Null(ToastCommand.Parse(text)!.Url);
        Assert.Equal("https://ghes.example.com/acme/web/actions/runs/9", ToastCommand.Parse(text, new[] { Ghes })!.Url);
        Assert.Null(ToastCommand.Parse(text, new[] { "other.example.com" })!.Url);
    }

    [Fact]
    public void Sso_page_from_a_server_is_accepted_only_for_that_server()
    {
        const string header = "required; url=https://ghes.example.com/orgs/acme/sso?authorization_request=1";

        Assert.Null(AccessCheck.SsoUrl(header));
        Assert.Equal("https://ghes.example.com/orgs/acme/sso?authorization_request=1", AccessCheck.SsoUrl(header, Ghes));
        Assert.Null(AccessCheck.SsoUrl("required; url=https://evil.example/x", Ghes));
        Assert.Equal("https://ghes.example.com/orgs/acme/sso", AccessCheck.SingleSignOn("acme", null, Ghes).Url);
    }

    [Fact]
    public void Missing_permission_on_a_server_points_to_the_servers_token_page()
    {
        var problem = AccessCheck.MissingPermission("acme", "Actions: read", TokenKind.Pasted, Ghes);

        Assert.Equal("https://ghes.example.com/settings/tokens", problem.Url);
        Assert.Contains(Ghes, problem.Message, StringComparison.Ordinal);
        Assert.Equal("https://ghes.example.com/settings/applications", AccessCheck.MissingPermission("acme", "Actions: read", TokenKind.SignedIn, Ghes).Url);
    }

    // ---------- tray icon and words ----------

    private static Snapshot Snap(params RunState[] states) => new("acme", false,
        states.Select((s, i) => new RunInfo(i + 1, "web", $"wf{i}", "main", "push", "me", s, Now, Now, "")).ToList(),
        Array.Empty<RunnerInfo>(), null, Now);

    [Fact]
    public void Tray_icon_shows_the_worst_state_of_all_accounts()
    {
        var idle = TrayStatus.For(Snap(RunState.Success));
        var failing = TrayStatus.For(Snap(RunState.Failure));
        var busy = TrayStatus.For(Snap(RunState.Running));
        var signIn = TrayStatus.For(Snap() with { Failure = FailureKind.SignInRequired });

        Assert.Equal(TrayState.Failing, TrayStatus.Worst(new[] { ("Personal", idle), ("Work", failing) }).State);
        Assert.Equal(TrayState.Busy, TrayStatus.Worst(new[] { ("Personal", idle), ("Work", busy) }).State);
        Assert.Equal(TrayState.Error, TrayStatus.Worst(new[] { ("Personal", failing), ("Work", signIn) }).State);
        Assert.Equal(TrayState.Unknown, TrayStatus.Worst(new[] { ("Personal", idle), ("Work", TrayStatus.For(null)) }).State);
    }

    [Fact]
    public void Tray_tip_names_each_account_worst_first_and_one_account_as_before()
    {
        var idle = TrayStatus.For(Snap(RunState.Success));
        var failing = TrayStatus.For(Snap(RunState.Failure, RunState.Failure));

        Assert.Equal("all passing", TrayStatus.Worst(new[] { ("Personal", idle) }).Tip);
        Assert.Equal("Work: 2 failing; Personal: all passing", TrayStatus.Worst(new[] { ("Personal", idle), ("Work", failing) }).Tip);
    }

    [Fact]
    public void Tray_state_of_one_account_matches_its_refresh()
    {
        Assert.Equal(new TrayStatus(TrayState.Unknown, "offline"), TrayStatus.For(Snap() with { Failure = FailureKind.Offline }));
        Assert.Equal(new TrayStatus(TrayState.Error, "paused (rate limit)"), TrayStatus.For(Snap() with { Failure = FailureKind.RateLimited }));
        Assert.Equal(new TrayStatus(TrayState.Busy, "2 running"), TrayStatus.For(Snap(RunState.Success), localBusy: 2));
    }

    [Fact]
    public void Notifications_name_the_account_only_when_there_are_several()
    {
        Assert.Equal("web failed", AccountLabels.Prefix("web failed", "Work", 1));
        Assert.Equal("Work: web failed", AccountLabels.Prefix("web failed", "Work", 2));
    }

    [Fact]
    public void Panel_section_header_has_the_name_owner_and_server()
    {
        Assert.Equal("Work  ·  contoso  ·  ghes.example.com", AccountLabels.Section(new AccountConfig { Name = "Work", Host = Ghes }, "contoso"));
        Assert.Equal("Personal  ·  octo", AccountLabels.Section(new AccountConfig { Name = "Personal" }, "octo"));
        Assert.Equal("octo", AccountLabels.Section(new AccountConfig { Owner = "octo" }, "octo"));
    }

    // ---------- GitHub Enterprise Server responses ----------

    private static string Run(long id, string conclusion) =>
        $$"""
        {"id":{{id}},"name":"CI","head_branch":"main","event":"push","actor":{"login":"me"},
         "status":"completed","conclusion":"{{conclusion}}",
         "created_at":"{{Now.AddMinutes(-id):O}}","updated_at":"{{Now.AddMinutes(-id + 2):O}}",
         "html_url":"https://ghes.example.com/contoso/billing/actions/runs/{{id}}"}
        """;

    /// <summary>A fake GitHub Enterprise Server 3.x: the REST API under /api/v3, no GitHub App installations.</summary>
    private static FakeHandler EnterpriseServer() => new((req, _) =>
    {
        Assert.Equal(Ghes, req.RequestUri!.Host);
        return req.RequestUri.PathAndQuery switch
        {
            "/api/v3/user" => FakeHandler.Json("""{"login":"me"}"""),
            "/api/v3/users/contoso" => FakeHandler.Json("""{"login":"contoso","type":"Organization","public_repos":1}"""),
            var p when p.StartsWith("/api/v3/orgs/contoso/repos", StringComparison.Ordinal) =>
                FakeHandler.Json($$"""[{"name":"billing","pushed_at":"{{Now.AddHours(-1):O}}","archived":false}]"""),
            "/api/v3/repos/contoso/billing/actions/runs?per_page=5" => FakeHandler.Json($$"""{"workflow_runs":[{{Run(1, "failure")}},{{Run(2, "success")}}]}"""),
            var p when p.StartsWith("/api/v3/orgs/contoso/actions/runners", StringComparison.Ordinal) =>
                FakeHandler.Json("""{"runners":[{"name":"build-01","status":"online","busy":false,"labels":[]}]}"""),
            var p when p.StartsWith("/api/v3/user/installations", StringComparison.Ordinal) =>
                throw new InvalidOperationException("The RunnerTray app does not exist on a GitHub Enterprise Server."),
            _ => FakeHandler.Status(HttpStatusCode.NotFound),
        };
    });

    [Theory]
    [InlineData(TokenKind.SignedIn)] // the administrator's app: maybe an OAuth app, which has no installations
    [InlineData(TokenKind.Pasted)]
    [InlineData(TokenKind.GitHubCli)]
    public async Task Enterprise_server_account_reads_runs_and_runners_through_its_api(TokenKind kind)
    {
        var handler = EnterpriseServer();
        var clock = new FakeClock { Now = Now };
        using var api = new ApiClient(new FakeTokens("t") { Kind = kind }, new ResponseCache(null), handler, clock.Delay, () => clock.Now, host: Ghes);
        var account = new AccountConfig { Id = "w", Host = Ghes, Owner = "contoso" };
        var config = new AppConfig { Accounts = { new AccountConfig { Id = "github" }, account } };
        config.Normalize();
        var source = new GitHubSource(config.ForAccount(config.Accounts[1]), api, () => Now);

        var snapshot = await source.FetchAsync(CancellationToken.None);

        Assert.Equal(FailureKind.None, snapshot.Failure);
        Assert.Equal(Ghes, snapshot.Host);
        Assert.Equal("contoso", snapshot.Owner);
        Assert.Equal(2, snapshot.Runs.Count);
        Assert.Single(snapshot.Runners);
        Assert.Null(snapshot.InstallUrl);
        Assert.All(handler.Requests, r => Assert.StartsWith("https://ghes.example.com/api/v3/", r.RequestUri!.AbsoluteUri, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Enterprise_server_sso_problem_links_to_the_server()
    {
        var sso = new Dictionary<string, string> { ["X-GitHub-SSO"] = "required; url=https://ghes.example.com/orgs/contoso/sso?x=1" };
        var handler = new FakeHandler((req, _) => req.RequestUri!.PathAndQuery switch
        {
            "/api/v3/user" => FakeHandler.Json("""{"login":"me"}"""),
            "/api/v3/users/contoso" => FakeHandler.Json("""{"login":"contoso","type":"Organization"}"""),
            _ => FakeHandler.Status(HttpStatusCode.Forbidden, "Resource protected by organization SAML enforcement.", sso),
        });
        using var api = new ApiClient(new FakeTokens("t"), new ResponseCache(null), handler, host: Ghes);
        var source = new GitHubSource(new AppConfig { Owner = "contoso" }, api, () => Now);

        var snapshot = await source.FetchAsync(CancellationToken.None);

        Assert.Equal(AccessProblemKind.SingleSignOn, snapshot.Access?.Kind);
        Assert.Equal("https://ghes.example.com/orgs/contoso/sso?x=1", snapshot.Access?.Url);
    }

    [Fact]
    public void Runner_alert_links_to_the_servers_runner_page()
    {
        var snapshot = Snap() with { OwnerIsOrg = true, Host = Ghes };
        var alert = new RunnerAlert(RunnerAlertKind.Offline, "build-01", TimeSpan.FromMinutes(6));

        var message = RunnerHealth.Message(new[] { alert }, snapshot)!;

        Assert.Equal("https://ghes.example.com/organizations/acme/settings/actions/runners", message.Url);
    }

    // ---------- shared settings ----------

    [Fact]
    public void Export_shares_accounts_without_their_ids_and_keeps_the_old_fields_for_1_2()
    {
        var config = new AppConfig { Accounts = { new AccountConfig { Id = "github", Owner = "me" }, new AccountConfig { Id = "w1", Host = Ghes, Owner = "contoso", ClientId = "Iv1.x" } } };

        var settings = JsonNode.Parse(SettingsTransfer.Export(config, false, Now))!["settings"]!.AsObject();

        var accounts = settings["accounts"]!.AsArray();
        Assert.Equal(2, accounts.Count);
        Assert.All(accounts, a => Assert.False(a!.AsObject().ContainsKey("id")));
        Assert.Equal(Ghes, accounts[1]!["host"]!.GetValue<string>());
        Assert.Equal("me", settings["owner"]!.GetValue<string>()); // RunnerTray 1.2 reads the first account
    }

    [Fact]
    public void Import_keeps_the_sign_in_of_an_account_on_the_same_server()
    {
        var mine = new AppConfig { Accounts = { new AccountConfig { Id = "github", Owner = "me" }, new AccountConfig { Id = "w1", Host = Ghes, Owner = "old" } } };
        var team = new AppConfig { Accounts = { new AccountConfig { Id = "x", Owner = "acme" }, new AccountConfig { Id = "y", Host = Ghes, Owner = "contoso" } } };

        var import = SettingsTransfer.Read(SettingsTransfer.Export(team, false, Now), mine);

        Assert.Null(import.Error);
        Assert.Equal(new[] { "github", "w1" }, import.Config!.Accounts.Select(a => a.Id));
        Assert.Equal(new[] { "acme", "contoso" }, import.Config.Accounts.Select(a => a.Owner));
        Assert.Contains(import.Changes, c => c.StartsWith("contoso: Owner: old → contoso", StringComparison.Ordinal));
    }

    [Fact]
    public void Import_of_a_file_from_1_2_changes_the_first_account()
    {
        var mine = new AppConfig { Accounts = { new AccountConfig { Id = "github", Owner = "me" }, new AccountConfig { Id = "w1", Host = Ghes, Owner = "contoso" } } };
        var file = """{"format":"runnertray-settings","version":1,"settings":{"owner":"acme","repos":["web"]}}""";

        var import = SettingsTransfer.Read(file, mine);

        Assert.Equal(new[] { "acme", "contoso" }, import.Config!.Accounts.Select(a => a.Owner));
        Assert.Equal(new[] { "web" }, import.Config.Accounts[0].Repos);
    }

    [Fact]
    public void Import_with_more_accounts_than_the_limit_warns()
    {
        var file = JsonSerializer.Serialize(new
        {
            format = SettingsTransfer.Format,
            version = 1,
            settings = new { accounts = Enumerable.Range(0, 7).Select(i => new { owner = $"o{i}" }).ToArray() },
        });

        var import = SettingsTransfer.Read(file, new AppConfig());

        Assert.Equal(AppConfig.MaxAccounts, import.Config!.Accounts.Count);
        Assert.Contains("7 accounts; only the first 5 are kept.", import.Warnings);
    }

    // ---------- team screen and feed ----------

    [Fact]
    public void Team_screen_and_feed_get_every_accounts_runs_named_by_account()
    {
        var personal = Snap(RunState.Success) with { Owner = "me" };
        var work = Snap(RunState.Failure) with { Owner = "contoso", Host = Ghes, Runners = new[] { new RunnerInfo("r1", true, false, Array.Empty<string>()) } };

        var all = AccountSnapshots.Combine(new[] { ("Personal", personal), ("Work", work) })!;

        Assert.Equal(2, all.Runs.Count);
        Assert.Contains(all.Runs, r => r.Repo == "Work/contoso/web" && r.State == RunState.Failure);
        Assert.Contains(all.Runs, r => r.Repo == "Personal/me/web");
        Assert.Single(all.Runners);
        var projects = CcTrayWriter.Projects(all).Select(p => p.Name).ToList();
        Assert.Contains("Work/contoso/web: wf0", projects); // the same repository name in two accounts stays two projects
        Assert.Contains("Personal/me/web: wf0", projects);
    }

    [Fact]
    public void Team_screen_with_one_account_is_as_before()
    {
        var personal = Snap(RunState.Success);

        Assert.Same(personal, AccountSnapshots.Combine(new[] { ("Personal", personal) }));
        Assert.Null(AccountSnapshots.Combine(Array.Empty<(string, Snapshot)>()));
    }

    [Fact]
    public void Combined_data_shows_an_accounts_problem_and_the_oldest_time()
    {
        var fresh = Snap(RunState.Success) with { DataAt = Now };
        var offline = Snap(RunState.Success) with { DataAt = Now.AddMinutes(-30), Failure = FailureKind.Offline, Error = "Offline" };

        var all = AccountSnapshots.Combine(new[] { ("A", fresh), ("B", offline) })!;

        Assert.True(all.Stale);
        Assert.Equal(Now.AddMinutes(-30), all.DataAt);
    }

    // ---------- organization policies ----------

    private static PolicySettings Policy(params (string Name, object Value)[] values) =>
        PolicySettings.Read(new DictionaryPolicyStore(values.ToDictionary(v => v.Name, v => v.Value)));

    private static AppConfig TwoAccounts() => new()
    {
        Accounts =
        {
            new AccountConfig { Id = "w", Host = Ghes, Owner = "contoso", Repos = { "billing" } },
            new AccountConfig { Id = "github", Owner = "me", Repos = { "mine" } },
            new AccountConfig { Id = "p2", Owner = "side-project" },
        },
    };

    [Fact]
    public void Owner_and_repos_policies_set_the_first_github_com_account_only()
    {
        var config = TwoAccounts();
        config.Normalize();

        config.ApplyPolicy(Policy(("Owner", "acme"), ("Repos", "web, api")));

        Assert.Equal("github", config.PolicyAccount!.Id);
        Assert.Equal("acme", config.Accounts[1].Owner);
        Assert.Equal(new[] { "web", "api" }, config.Accounts[1].Repos);
        Assert.Equal("contoso", config.Accounts[0].Owner); // GitHub Enterprise Server: the user's
        Assert.Equal(new[] { "billing" }, config.Accounts[0].Repos);
        Assert.Equal("side-project", config.Accounts[2].Owner); // another github.com account: the user's
    }

    [Fact]
    public void Account_policy_keeps_the_users_own_values_in_the_file_and_gives_them_back()
    {
        var path = TempFile(JsonSerializer.Serialize(new
        {
            accounts = new object[] { new { id = "github", owner = "me", repos = new[] { "mine" } }, new { id = "w", host = Ghes, owner = "contoso" } },
        }));
        var policy = Policy(("Owner", "acme"), ("Repos", "web"));

        var config = AppConfig.Load(path, policy);
        Assert.Equal("acme", config.Accounts[0].Owner);
        var copy = config.Clone(); // like the Settings window
        Assert.Equal("acme", copy.Accounts[0].Owner);
        copy.RunCount = 25;
        copy.Save(path);

        var written = JsonNode.Parse(File.ReadAllText(path))!["accounts"]![0]!;
        Assert.Equal("me", written["owner"]!.GetValue<string>());
        Assert.Equal("mine", written["repos"]![0]!.GetValue<string>());
        var without = AppConfig.Load(path);
        Assert.Equal("me", without.Accounts[0].Owner);
        Assert.Equal(25, without.RunCount);

        config.ApplyPolicy(PolicySettings.None);
        Assert.Equal("me", config.Accounts[0].Owner); // at once, when the policy is removed
        Assert.Equal(new[] { "mine" }, config.Accounts[0].Repos);
    }

    [Fact]
    public void Account_policy_moves_with_the_first_github_com_account()
    {
        var config = TwoAccounts();
        config.Normalize();
        var policy = Policy(("Owner", "acme"));
        config.ApplyPolicy(policy);

        // The user moves the other github.com account above it (Settings, Move up), then saves.
        (config.Accounts[1], config.Accounts[2]) = (config.Accounts[2], config.Accounts[1]);
        config.ApplyPolicy(policy);

        Assert.Equal("p2", config.PolicyAccount!.Id);
        Assert.Equal("acme", config.Accounts[1].Owner);
        Assert.Equal("me", config.Accounts[2].Owner); // its own value is back
        config.ApplyPolicy(PolicySettings.None);
        Assert.Equal("side-project", config.Accounts[1].Owner);
    }

    [Fact]
    public void Allowed_hosts_policy_refuses_other_servers_in_words()
    {
        var policy = Policy(("AllowedHosts", new[] { "github.com", "ghe.contoso.com" }));

        Assert.Null(AppConfig.HostRefused(policy, "github.com"));
        Assert.Null(AppConfig.HostRefused(policy, "GHE.contoso.com"));
        Assert.Equal("Set by your organization: only these servers are allowed: github.com, ghe.contoso.com.", AppConfig.HostRefused(policy, Ghes));
        Assert.Null(AppConfig.HostRefused(PolicySettings.None, Ghes));
    }

    [Fact]
    public void A_refused_server_is_not_opened_from_notifications()
    {
        var config = TwoAccounts();
        config.Normalize();
        config.ApplyPolicy(Policy(("AllowedHosts", new[] { "github.com" })));

        Assert.Empty(GitHubHosts.Enterprise(config));
        var text = new ToastCommand(ToastAction.Open, "https://ghes.example.com/x").Format();
        Assert.Null(ToastCommand.Parse(text, GitHubHosts.Enterprise(config))!.Url);
    }

    [Fact]
    public async Task An_account_on_a_refused_server_is_never_used_and_says_why()
    {
        var account = new AccountConfig { Id = "w", Host = Ghes, Owner = "contoso" };
        var reason = AppConfig.HostRefused(Policy(("AllowedHosts", "github.com")), Ghes)!;
        var source = new BlockedSource(account, reason);

        var snapshot = await source.FetchAsync(CancellationToken.None);
        var jobs = await source.FetchJobsAsync(Snap(RunState.Failure).Runs[0], CancellationToken.None);

        Assert.Equal(FailureKind.Forbidden, snapshot.Failure);
        Assert.Equal(reason, snapshot.Error);
        Assert.Equal(Ghes, snapshot.Host);
        Assert.Equal(reason, jobs.Error);
        Assert.True(snapshot.Blocked);
        Assert.NotEqual(TrayState.Error, TrayStatus.For(snapshot).State); // not a problem the user can fix: not red
    }

    // ---------- demo ----------

    [Fact]
    public async Task Demo_has_a_github_com_and_an_enterprise_server_account()
    {
        var accounts = DemoSource.Accounts();
        var work = await new DemoSource(enterprise: true).FetchAsync(CancellationToken.None);

        Assert.Equal(new[] { "northwind-labs", "contoso" }, accounts.Select(a => a.Owner));
        Assert.True(accounts[0].IsDotCom);
        Assert.Equal(DemoSource.EnterpriseHost, accounts[1].Host);
        Assert.Equal(DemoSource.EnterpriseHost, work.Host);
        Assert.All(work.Runs, r => Assert.True(GitHubHosts.IsPage(r.Url, new[] { DemoSource.EnterpriseHost })));
        Assert.Empty(await new DemoSource(enterprise: true).FetchLocalAsync(CancellationToken.None));
    }

    private static string TempFile(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"runnertray-accounts-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        return path;
    }
}
