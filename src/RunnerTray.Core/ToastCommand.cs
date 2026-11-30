namespace RunnerTray;

/// <summary>What a click on a notification or on one of its buttons does.</summary>
public enum ToastAction
{
    /// <summary>Open the page (the run), or the panel when there is no page. The toast body and "Open run".</summary>
    Open,

    /// <summary>Open the logs of the failed job, or the run when that is not known.</summary>
    OpenLogs,

    /// <summary>Add the workflow to the mute list and save the settings.</summary>
    Mute,

    /// <summary>"Turn on" in the Start with Windows offer (<see cref="StartupOffer"/>).</summary>
    TurnOnStartup,

    /// <summary>"Not now" in the Start with Windows offer: nothing changes.</summary>
    NotNow,

    /// <summary>Open Settings on the General tab. The body of the Start with Windows offer.</summary>
    OpenSettings,
}

/// <summary>
/// One click on a notification, sent through Windows as a short text ("action=mute;mute=acme%2Fapi%2FCI").
/// Windows gives the text back when the user clicks, also when RunnerTray had to start first.
/// </summary>
/// <param name="Action">What to do.</param>
/// <param name="Url">The run page. Null for an app message without a page.</param>
/// <param name="RunId">The run, to find its failed job for <see cref="ToastAction.OpenLogs"/>. 0: none.</param>
/// <param name="Mute">The pattern for <see cref="ToastAction.Mute"/>. Null otherwise.</param>
public sealed record ToastCommand(ToastAction Action, string? Url = null, long RunId = 0, string? Mute = null)
{
    /// <summary>The text Windows keeps with the toast or the button.</summary>
    public string Format()
    {
        var parts = new List<string> { $"action={Name(Action)}" };
        if (!string.IsNullOrEmpty(Url)) parts.Add($"url={Uri.EscapeDataString(Url)}");
        if (RunId != 0) parts.Add($"run={RunId}");
        if (!string.IsNullOrEmpty(Mute)) parts.Add($"mute={Uri.EscapeDataString(Mute)}");
        return string.Join(";", parts);
    }

    /// <summary>Reads the text from <see cref="Format"/>. Null when it is empty or not from RunnerTray.</summary>
    /// <param name="text">The text Windows gave back.</param>
    /// <param name="hosts">The GitHub Enterprise Servers of the configured accounts: their pages may be opened too.</param>
    public static ToastCommand? Parse(string? text, IEnumerable<string>? hosts = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                values[part[..eq].Trim()] = Uri.UnescapeDataString(part[(eq + 1)..]);
            }
        }

        ToastAction? action = values.GetValueOrDefault("action") switch
        {
            "open" => ToastAction.Open,
            "logs" => ToastAction.OpenLogs,
            "mute" => ToastAction.Mute,
            "startup-on" => ToastAction.TurnOnStartup,
            "not-now" => ToastAction.NotNow,
            "settings" => ToastAction.OpenSettings,
            _ => null,
        };
        if (action is null)
        {
            return null;
        }

        var url = values.GetValueOrDefault("url");
        if (url is not null && !GitHubHosts.IsPage(url, hosts))
        {
            url = null; // only open GitHub pages, never a file, another site or another program
        }

        var mute = values.GetValueOrDefault("mute");
        if (action == ToastAction.Mute && string.IsNullOrWhiteSpace(mute))
        {
            return null;
        }

        _ = long.TryParse(values.GetValueOrDefault("run"), out var runId);
        return new ToastCommand(action.Value, url, runId, string.IsNullOrWhiteSpace(mute) ? null : mute);
    }

    private static string Name(ToastAction action) => action switch
    {
        ToastAction.OpenLogs => "logs",
        ToastAction.Mute => "mute",
        ToastAction.TurnOnStartup => "startup-on",
        ToastAction.NotNow => "not-now",
        ToastAction.OpenSettings => "settings",
        _ => "open",
    };
}
