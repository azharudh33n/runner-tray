namespace RunnerTray;

/// <summary>
/// `RunnerTray.exe --selftest`: creates every window once with demo data, draws it, and exits.
/// Exit code 0 means the published app starts and renders; used by the release workflow.
/// </summary>
internal static class SelfTest
{
    public static int Run()
    {
        try
        {
            var demo = new DemoSource();
            var snapshot = demo.FetchAsync(CancellationToken.None).GetAwaiter().GetResult();
            var local = demo.FetchLocalAsync(CancellationToken.None).GetAwaiter().GetResult();

            using (var popup = new PopupForm { AutoHide = false, Opacity = 0, Location = new Point(-4000, -4000) })
            {
                popup.Show();
                popup.ShowSnapshot(snapshot);
                popup.ShowLocal(local);
                popup.ShowSnapshot(snapshot with { Failure = FailureKind.SignInRequired });
                popup.ShowSnapshot(snapshot with { Failure = FailureKind.RateLimited, RetryAt = DateTimeOffset.Now.AddMinutes(5) });
                var accounts = DemoSource.Accounts();
                var work = new DemoSource(enterprise: true).FetchAsync(CancellationToken.None).GetAwaiter().GetResult();
                popup.ShowAccounts(new[]
                {
                    new PanelSection(accounts[0], snapshot, "Filtered: branch main"),
                    new PanelSection(accounts[1], work with { Failure = FailureKind.SignInRequired }, null),
                });
                Render(popup);
            }

            var demoConfig = new AppConfig { Accounts = DemoSource.Accounts() };
            using (var settings = new SettingsForm(demoConfig, _ => "Self-test", StartupState.DisabledInWindows, false)) Render(settings);
            using (var account = new AccountForm(demoConfig.Accounts[1], adding: false)) Render(account);
            using (var enterprise = new EnterpriseSignInForm(demoConfig.Accounts[1], canUseApp: false)) Render(enterprise);
            using (var diagnostics = new DiagnosticsForm(() => "self-test")) Render(diagnostics);
            using (var rules = new WorkflowRulesForm(new[] { new WorkflowRule("web/Deploy", WorkflowNotify.All) }, new[] { "docs" })) Render(rules);
            using (var welcome = new WelcomeForm(new WelcomeOptions(
                _ => Task.FromResult(TokenKind.None), _ => false, _ => Task.FromException<OwnerList>(new OperationCanceledException()), StartupState.On, "")))
            {
                Render(welcome);
            }
            using (var uninstall = new UninstallForm(installed: true)) Render(uninstall);
            using (var team = new TeamScreenForm("", fullScreen: false))
            {
                team.ShowSnapshot(snapshot);
                Render(team);
            }

            CheckFeed(snapshot);
            using (var signIn = new SignInForm(_ => Task.FromException<DeviceCode>(new OperationCanceledException()), (_, _) => Task.FromException<TokenSet>(new OperationCanceledException())))
            {
                signIn.CreateControl();
            }

            foreach (var state in Enum.GetValues<TrayState>()) _ = Icons.Get(state);
            Log.Info("Self-test passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error("Self-test failed", ex);
            return 1;
        }
    }

    /// <summary>
    /// Starts the CCTray feed on a free loopback port, reads cctray.xml once and stops it. Proves a normal user
    /// can listen on 127.0.0.1 without a URL reservation.
    /// </summary>
    private static void CheckFeed(Snapshot snapshot)
    {
        using var feed = new FeedServer();
        feed.Publish(snapshot);
        if (feed.Start(0) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        using var client = new System.Net.Sockets.TcpClient();
        client.ReceiveTimeout = 5000;
        client.Connect(System.Net.IPAddress.Loopback, feed.Port);
        using var stream = client.GetStream();
        var request = System.Text.Encoding.ASCII.GetBytes($"GET {FeedRoutes.XmlPath} HTTP/1.1\r\nHost: 127.0.0.1:{feed.Port}\r\n\r\n");
        stream.Write(request);
        using var reader = new StreamReader(stream);
        var answer = reader.ReadToEnd();
        if (!answer.StartsWith("HTTP/1.1 200 OK", StringComparison.Ordinal) || !answer.Contains("<Projects>", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The CCTray feed did not answer.");
        }
    }

    private static void Render(Form form)
    {
        form.CreateControl();
        form.PerformLayout();
        using var bmp = new Bitmap(Math.Max(1, form.Width), Math.Max(1, form.Height));
        form.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
    }
}
