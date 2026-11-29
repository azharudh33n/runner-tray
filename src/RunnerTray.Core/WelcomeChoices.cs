namespace RunnerTray;

/// <summary>What the welcome window changes in the settings.</summary>
public static class WelcomeChoices
{
    /// <summary>
    /// Puts the owner and the repositories chosen in the welcome window on <paramref name="account"/>, but only the
    /// ones the user changed from what the window showed at first (<paramref name="shownOwner"/> and
    /// <paramref name="shownRepos"/>, the account's own values). So a reinstall that keeps its settings, or a preset
    /// from the IT department, keeps its owner and repositories when the user only selects Done. True when the
    /// account changed.
    /// </summary>
    public static bool Apply(
        AccountConfig account, string shownOwner, IEnumerable<string> shownRepos, string chosenOwner, IEnumerable<string> chosenRepos)
    {
        var changed = false;
        chosenOwner = (chosenOwner ?? "").Trim();
        if (!string.Equals(chosenOwner, (shownOwner ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
        {
            account.Owner = chosenOwner;
            changed = true;
        }

        var repos = AppConfig.CleanList(chosenRepos.ToList(), AppConfig.MaxRepos);
        if (!repos.SequenceEqual(AppConfig.CleanList(shownRepos.ToList(), AppConfig.MaxRepos), StringComparer.OrdinalIgnoreCase))
        {
            account.Repos = repos;
            changed = true;
        }

        return changed;
    }
}
