using Microsoft.Toolkit.Uwp.Notifications;
using Windows.UI.Notifications;

namespace RunnerTray;

/// <summary>
/// Windows toast notifications with buttons (Microsoft.Toolkit.Uwp.Notifications). Only this class uses the
/// library, so a later move to the Windows App SDK changes one file.
///
/// The first use registers RunnerTray with Windows under HKCU (see <see cref="ToastRegistration"/>), so demo
/// mode, UI tests and the self-test never create this class. A click calls the handler from
/// <see cref="OnActivated"/> on a background thread. When RunnerTray is not running, Windows starts it with
/// "-ToastActivated" and passes the click on as soon as <see cref="TryCreate"/> runs; a click that comes before
/// the handler is set waits for it (<see cref="ClickInbox{T}"/>).
/// </summary>
internal sealed class Toasts
{
    private readonly ClickInbox<ToastCommand> _clicks = new();
    private bool _settingLogged;

    private Toasts()
    {
    }

    /// <summary>Sets what a click on a toast or on one of its buttons does, and gives it the clicks that came before. Called on a background thread.</summary>
    public void OnActivated(Action<ToastCommand> handler) => _clicks.SetHandler(handler);

    /// <summary>Registers for clicks. Null when toasts are not available; the caller then uses balloons.</summary>
    /// <param name="enterpriseHosts">The GitHub Enterprise Servers of the accounts now: a click may open their pages too.</param>
    public static Toasts? TryCreate(Func<IEnumerable<string>>? enterpriseHosts = null)
    {
        try
        {
            var toasts = new Toasts();
            ToastNotificationManagerCompat.OnActivated += e =>
            {
                if (ToastCommand.Parse(e.Argument, enterpriseHosts?.Invoke()) is { } command)
                {
                    toasts._clicks.Post(command);
                }
            };
            return toasts;
        }
        catch (Exception ex)
        {
            Log.Warn($"Toast notifications are not available, balloons are used: {ex.Message}");
            return null;
        }
    }

    /// <summary>True when RunnerTray was started by a click on a toast.</summary>
    public static bool StartedByClick(string[] args) =>
        args.Contains(ToastRegistration.ActivatedArgument, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Shows the message as a toast. False when that failed and the caller must show a balloon instead
    /// (the reason is logged). True also when the user turned RunnerTray's notifications off in Windows.
    /// </summary>
    /// <param name="message">Title, text, and the run for the buttons.</param>
    /// <param name="sound">Play the Windows notification sound.</param>
    /// <param name="important">A failure or warning: the toast stays on screen longer (about 25 seconds instead of 7).</param>
    public bool Show(NotificationMessage message, bool sound, bool important = false) => TryShow(
        message.Title,
        message.Text,
        builder =>
        {
            if (message.Run is { } run)
            {
                builder.AddButton(new ToastButton(Strings.ToastOpenRun, new ToastCommand(ToastAction.Open, run.Url).Format()));
                builder.AddButton(new ToastButton(Strings.ToastOpenLogs, new ToastCommand(ToastAction.OpenLogs, run.Url, run.Id).Format()));
                if (message.MutePattern is { } pattern)
                {
                    builder.AddButton(new ToastButton(Strings.ToastMuteWorkflow, new ToastCommand(ToastAction.Mute, Mute: pattern).Format()));
                }
            }
        },
        new ToastCommand(ToastAction.Open, message.Url),
        sound,
        important);

    /// <summary>
    /// The Start with Windows offer after an update (<see cref="StartupOffer"/>): "Turn on" and "Not now". A click on
    /// the toast itself opens Settings on the General tab. False when the caller must show a balloon instead.
    /// </summary>
    public bool ShowStartupOffer(bool sound) => TryShow(
        Strings.StartupOfferTitle,
        Strings.StartupOfferText,
        builder => builder
            .AddButton(new ToastButton(Strings.StartupOfferTurnOn, new ToastCommand(ToastAction.TurnOnStartup).Format()))
            .AddButton(new ToastButton(Strings.StartupOfferNotNow, new ToastCommand(ToastAction.NotNow).Format())),
        new ToastCommand(ToastAction.OpenSettings),
        sound,
        important: true); // stays longer on screen, so the user has time to choose

    private bool TryShow(string title, string text, Action<ToastContentBuilder> addButtons, ToastCommand launch, bool sound, bool important)
    {
        try
        {
            var notifier = ToastNotificationManagerCompat.CreateToastNotifier();
            var setting = notifier.Setting;
            if (setting != NotificationSetting.Enabled)
            {
                if (!_settingLogged)
                {
                    _settingLogged = true;
                    Log.Warn($"Windows does not show RunnerTray's toasts ({setting}).");
                }

                // The user's choice in Windows Settings also applies to balloons; a policy or a broken setup does not.
                return setting is NotificationSetting.DisabledForApplication or NotificationSetting.DisabledForUser;
            }

            var builder = new ToastContentBuilder()
                .AddText(title, hintMaxLines: 1)
                .AddText(text);
            addButtons(builder);
            builder.AddAudio(new ToastAudio { Silent = !sound });
            if (important)
            {
                builder.SetToastDuration(ToastDuration.Long);
            }

            var content = builder.GetToastContent();
            content.Launch = launch.Format();
            notifier.Show(new ToastNotification(content.GetXml()) { ExpirationTime = DateTimeOffset.Now.AddDays(1) });
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Toast failed, a balloon is used: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Removes what toasts registered: the notification history, the registry keys and the icon file.
    /// Never throws. Calling it registers the identity of this process for a moment, then removes it.
    /// </summary>
    public static void Uninstall(string appFolder)
    {
        try
        {
            ToastNotificationManagerCompat.Uninstall();
        }
        catch (Exception ex)
        {
            Log.Warn($"Removing toast notifications failed: {ex.Message}");
        }

        // Identities Windows gave RunnerTray when it started another way.
        ToastRegistration.CurrentUser.Remove(appFolder);
    }
}
