using System.Text.Json;

namespace RunnerTray;

/// <summary>An account RunnerTray can watch: the signed-in user or one of their organizations.</summary>
/// <param name="Login">The GitHub login.</param>
/// <param name="IsOrg">True for an organization.</param>
/// <param name="Installed">True or false when the GitHub App installations are known; null when not known.</param>
public sealed record OwnerChoice(string Login, bool IsOrg, bool? Installed)
{
    /// <summary>Text for the list, for example "acme (organization, RunnerTray not installed)".</summary>
    public string Label(bool yourAccount) =>
        yourAccount
            ? Lang.Format(Strings.OwnerYourAccount, Login, Installation)
            : Lang.Format(Strings.OwnerOrganization, Login, Installation);

    private string Installation => Installed switch
    {
        true => Strings.OwnerInstalled,
        false => Strings.OwnerNotInstalled,
        null => "",
    };
}

/// <summary>The signed-in user and the owners they can watch, for the welcome window.</summary>
public sealed record OwnerList(string Login, IReadOnlyList<OwnerChoice> Owners);

/// <summary>Reads the owners for the welcome window: one request each, one at a time, through <see cref="ApiClient"/>.</summary>
public static class OwnerChoices
{
    /// <summary>
    /// The signed-in user first, then their organizations from /user/orgs and, when signed in with GitHub,
    /// from the app's installations. An organization list that cannot be read leaves only the user.
    /// </summary>
    public static async Task<OwnerList> LoadAsync(ApiClient api, CancellationToken ct)
    {
        using var me = await api.GetJsonAsync("user", ct);
        var login = me.RootElement.GetProperty("login").GetString()!;

        var orgs = new List<string>();
        try
        {
            using var list = await api.GetJsonAsync("user/orgs?per_page=100", ct);
            orgs.AddRange(list.RootElement.EnumerateArray().Select(o => Login(o)).Where(l => l.Length > 0));
        }
        catch (GitHubException ex) when (ex.Kind is FailureKind.Forbidden or FailureKind.NotFound)
        {
            // A token without organization access: the user can still watch their own account.
        }

        // Installations exist only for "Sign in with GitHub" tokens; other tokens get an error.
        HashSet<string>? installed = null;
        if (api.Tokens.Kind == TokenKind.SignedIn)
        {
            try
            {
                using var installs = await api.GetJsonAsync("user/installations?per_page=100", ct);
                installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var i in installs.RootElement.GetProperty("installations").EnumerateArray())
                {
                    if (i.TryGetProperty("account", out var account) && Login(account) is { Length: > 0 } name)
                    {
                        installed.Add(name);
                        if (account.TryGetProperty("type", out var type) && type.GetString() == "Organization") orgs.Add(name);
                    }
                }
            }
            catch (GitHubException ex) when (ex.Kind is FailureKind.Forbidden or FailureKind.NotFound)
            {
                // Not known; the list shows no installation state.
            }
        }

        bool? Installed(string name) => installed is null ? null : installed.Contains(name);

        var owners = new List<OwnerChoice> { new(login, false, Installed(login)) };
        owners.AddRange(orgs
            .Where(o => !string.Equals(o, login, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(o => o, StringComparer.OrdinalIgnoreCase)
            .Select(o => new OwnerChoice(o, true, Installed(o))));
        return new OwnerList(login, owners);
    }

    private static string Login(JsonElement e) =>
        e.TryGetProperty("login", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString()! : "";
}
