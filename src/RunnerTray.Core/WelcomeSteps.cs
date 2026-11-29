namespace RunnerTray;

/// <summary>Which steps of the welcome window can be used.</summary>
public static class WelcomeSteps
{
    /// <summary>
    /// True when RunnerTray can read GitHub, so step 2 (what to watch) and Done are on. Before that, Sign in is
    /// the default button and only Skip closes the window. A GitHub CLI sign-in counts once the user chose to use
    /// it. An added GitHub Enterprise Server account also allows Done: that account has its own sign-in.
    /// </summary>
    /// <param name="kind">The sign-in RunnerTray found or the user made.</param>
    /// <param name="cliChosen">The user selected "Use the GitHub CLI sign-in".</param>
    /// <param name="enterpriseAdded">The user added a GitHub Enterprise Server account in the welcome window.</param>
    public static bool CanFinish(TokenKind kind, bool cliChosen, bool enterpriseAdded = false) => enterpriseAdded || kind switch
    {
        TokenKind.SignedIn or TokenKind.Environment or TokenKind.Pasted => true,
        TokenKind.GitHubCli => cliChosen,
        _ => false,
    };

    /// <summary>True when step 2 (the owner and the repositories) can be changed: only with a github.com sign-in.</summary>
    public static bool CanChooseWatch(TokenKind kind, bool cliChosen) => CanFinish(kind, cliChosen);
}
