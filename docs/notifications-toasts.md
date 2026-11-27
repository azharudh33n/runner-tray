# Toast notifications with buttons: research spike

Status: research only (RunnerTray 1.1). No toast code is in the app.

## Question

Can RunnerTray show Windows toast notifications with buttons ("Open run", "Open logs", "Mute
workflow") and handle the clicks? RunnerTray is an unpackaged WinForms app on .NET 8. Velopack
installs it per user.

## Short answer

Yes. Both libraries can do this for an unpackaged app. Both need the target framework
`net8.0-windows10.0.17763.0` (Windows 10 version 1809 or later). Neither needs MSIX packaging.

## What we use today

`NotifyIcon.ShowBalloonTip`. On Windows 10 and 11, Windows shows a balloon as a toast in the
notification center. A balloon has no buttons. A click on it gives one event without a value
(`BalloonTipClicked`). RunnerTray opens the most recent run.

## Option 1: Microsoft.Toolkit.Uwp.Notifications (Windows Community Toolkit 7.1.3)

- **How it works:** `ToastContentBuilder` makes the toast XML.
  `ToastNotificationManagerCompat` shows it and gives the `OnActivated` event with the button
  arguments.
- **AUMID and shortcut:** not necessary. For unpackaged apps, the library writes the AUMID, the
  display name, the icon and a COM activator under `HKCU\Software\Classes`. It does not need a
  Start menu shortcut.
- **Clicks when the app is closed:** Windows starts `RunnerTray.exe -ToastActivated`. The app must
  then handle `OnActivated`. The single-instance logic must not stop this start.
- **Uninstall:** call `ToastNotificationManagerCompat.Uninstall()`. It removes the registry keys
  and the old toasts. Add this to `Uninstall.cs`.
- **Size:** the package is small (about 100 KB). The TFM change adds the Windows SDK projection,
  `Microsoft.Windows.SDK.NET.dll`: 24.7 MB (measured, version 10.0.19041.45, not trimmed). Velopack
  delta updates send it one time only.
- **Risks:** the Windows Community Toolkit 8 does not include this package. Microsoft points new
  apps to the Windows App SDK. Version 7.1.3 works, but gets only few fixes.

## Option 2: Windows App SDK `AppNotificationManager` (1.4 or later)

- **How it works:** `AppNotificationBuilder` makes the toast. `AppNotificationManager.Default`
  shows it and gives the `NotificationInvoked` event.
- **AUMID and shortcut:** not necessary. `Register(displayName, iconUri)` (1.4 or later) registers
  an unpackaged app. No Start menu shortcut.
- **Runtime:** the app needs the Windows App SDK runtime. There are two ways:
  - Framework-dependent: install the runtime (MSIX framework packages) with the app. The
    Velopack setup must run the runtime installer. Company PCs can block this.
  - Self-contained (`WindowsAppSDKSelfContained`): the runtime files go into the app folder.
- **Clicks when the app is closed:** Windows starts the app. The app reads the arguments from
  `AppInstance.GetCurrent().GetActivatedEventArgs()`.
- **Size:** the TFM change adds the same 24.7 MB. The self-contained runtime adds more (many MB;
  not measured).
- **Risks:** more moving parts (bootstrapper or self-contained runtime, version updates). Fewer
  samples for WinForms. Registration must be removed on uninstall (`Unregister()`).

## Common points

- **TFM change:** only `src/RunnerTray` changes to `net8.0-windows10.0.17763.0`. Core and the
  tests can stay on `net8.0-windows`. The minimum Windows version stays Windows 10 1809 or later.
- **Focus and Do Not Disturb:** Windows applies them to toasts and balloons. RunnerTray only checks
  for full-screen apps and presentations (`SHQueryUserNotificationState`) and can keep that check.
- **Settings:** toasts appear in Windows Settings > Notifications under the display name, so users
  can turn them off per app.
- **Fallback:** keep the balloon when toasts fail (Group Policy can turn toasts off).
- **Velopack:** the app folder is `%LOCALAPPDATA%\RunnerTray\current`. Its path does not change
  after an update, so the COM registration stays correct. Test this after an update and after an
  uninstall.
- **Accessibility:** Narrator reads toasts and their buttons. Use short button text.

## Comparison

| | Toolkit 7.1.3 | Windows App SDK |
|---|---|---|
| Unpackaged app | Yes | Yes (1.4 or later is easiest) |
| Start menu shortcut or AUMID work | None (library does it) | None (`Register`) |
| Extra runtime | None | Runtime installer or self-contained files |
| Size added | about 25 MB (Windows SDK projection) | about 25 MB plus the runtime |
| Future support | Maintenance only | Active |
| Work for RunnerTray | Small | Medium |

## Recommendation

Use **Microsoft.Toolkit.Uwp.Notifications 7.1.3** for the first version (1.2). It needs no
runtime, no shortcut and little code. Keep the toast code in one class behind an interface, so a
change to the Windows App SDK is easy later. Keep the balloon as the fallback.

Before work starts:

1. Measure the installer and the delta size after the TFM change.
2. Test on a clean Windows 10 1809 PC and on Windows 11: show, click each button with the app open
   and closed, update with Velopack, uninstall.
3. Do not add "Mute workflow" as a background action. Start the app (foreground activation) and
   save the mute in `config.json`.
