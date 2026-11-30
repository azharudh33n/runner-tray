# RunnerTray admin guide

This guide is for IT administrators who install RunnerTray on many PCs. It tells you how to install
RunnerTray silently, how to give new users default settings, and how to set settings that users cannot
change (Group Policy or Intune).

RunnerTray 1.3 and later supports everything in this guide.

## Contents

- [Install silently](#install-silently)
- [Deploy to many users](#deploy-to-many-users)
- [Default settings for new users (preset.json)](#default-settings-for-new-users-presetjson)
- [Policies (Group Policy and Intune)](#policies-group-policy-and-intune)
- [Uninstall silently](#uninstall-silently)
- [Where RunnerTray keeps its data](#where-runnertray-keeps-its-data)
- [Network: proxy and firewall](#network-proxy-and-firewall)

## Install silently

RunnerTray installs for one Windows user. It needs no administrator rights.

```powershell
RunnerTray-win-Setup.exe --silent
```

On an ARM64 PC, use `RunnerTray-win-arm64-Setup.exe --silent`.

- RunnerTray installs to `%LOCALAPPDATA%\RunnerTray` of the user who runs Setup.exe. There is no
  install for all users of a PC: run Setup.exe once for each user, in that user's context.
- Setup.exe starts RunnerTray when it is done. For a new user (no Start with Windows entry and no settings),
  Setup.exe turns on **Start with Windows** (unless a [policy](#policies-group-policy-and-intune) says otherwise)
  and RunnerTray shows the welcome window. Setup.exe over an existing copy keeps the users Start with Windows
  choice, the Task Manager setting and the settings, and shows no welcome window.
- After an update, a user with Start with Windows off (not turned off in Task Manager) gets one notification
  that offers to turn it on. A Start with Windows policy stops this offer.
- RunnerTray updates itself from GitHub Releases. To control updates, use the `AutoUpdate` and
  `UpdateChannel` [policies](#policies-group-policy-and-intune).
- Download both Setup.exe files and `SHA256SUMS.txt` from the
  [release page](https://github.com/azharudh33n/runner-tray/releases/latest). Check the hash before you
  deploy: `Get-FileHash RunnerTray-win-Setup.exe -Algorithm SHA256`.

RunnerTray is not code-signed yet. Windows SmartScreen can warn the first time a user runs Setup.exe by
hand. A silent install from a deployment tool does not show this warning.

## Deploy to many users

Because RunnerTray installs per user, deploy it in the **user** context.

**Microsoft Intune.** Add a Win32 app:

1. Wrap `RunnerTray-win-Setup.exe` with the
   [Microsoft Win32 Content Prep Tool](https://github.com/microsoft/Microsoft-Win32-Content-Prep-Tool).
2. Install command: `RunnerTray-win-Setup.exe --silent`.
3. Uninstall command: `%LOCALAPPDATA%\RunnerTray\Update.exe --uninstall --silent`.
4. Install behavior: **User**.
5. Detection rule: file `%LOCALAPPDATA%\RunnerTray\RunnerTray.exe` exists.
6. Assign the app to user groups.

**Configuration Manager (SCCM).** Make an application with a script installer. Use the same install and
uninstall commands, set **Installation behavior** to **Install for user**, and use the same detection
rule. Deploy it to user collections.

**winget.** When the package is in the winget catalog, users can install it with:

```powershell
winget install RunnerTray.RunnerTray --silent
```

The winget package uses the same Setup.exe, with user scope.

**Logon script.** You can also run Setup.exe from a logon script. Setup.exe does nothing visible when the
same version is already installed, but it takes time, so check for
`%LOCALAPPDATA%\RunnerTray\RunnerTray.exe` first.

## Default settings for new users (preset.json)

Put a file at `%ProgramData%\RunnerTray\preset.json` (usually `C:\ProgramData\RunnerTray\preset.json`).
When a user starts RunnerTray for the first time (the user has no settings file yet), RunnerTray copies
the preset into the user's settings file, `%APPDATA%\RunnerTray\config.json`.

- RunnerTray reads the preset **only on a user's first start**. If you change the preset later, users who
  already started RunnerTray keep their own settings. To change settings for every user, use
  [policies](#policies-group-policy-and-intune).
- Users can change every preset value in Settings. A setting that a policy sets cannot be changed.
- The preset has the same shape as `config.json`. A file made with **Settings > General > Export
  settings…** also works: make the settings on one PC, export them, and copy the file to
  `preset.json`.
- Names are not case-sensitive. RunnerTray ignores names it does not know, and keeps values in safe
  ranges (for example, at most 100 repositories).
- If the preset has an error or is larger than 1 MB, RunnerTray does not use it, starts with the default
  settings, and writes the problem to its log.
- Accounts in the preset never use a sign-in that is already on the PC: RunnerTray removes their `id`,
  and each user signs in.
- **Protect the file.** Every user of a PC can create folders and files in `%ProgramData%`, so a user
  could put a preset there for other users. RunnerTray uses the preset only when the
  `RunnerTray` folder and `preset.json` are both owned by Administrators, SYSTEM or TrustedInstaller,
  and no one else can write to them, delete them, change their permissions or take ownership.
  Otherwise RunnerTray ignores the preset, writes the reason to its log, and **Diagnostics** shows
  "preset.json ignored: not protected".

Create the folder with locked-down permissions. Run these commands as administrator, then copy
`preset.json` into the folder:

```powershell
$dir = "$env:ProgramData\RunnerTray"
New-Item -ItemType Directory -Force $dir | Out-Null
takeown /F $dir /A /R /D Y                # owner: Administrators, also of files a user put there
icacls $dir /reset /T                     # removes permissions a user added
icacls $dir /inheritance:r /grant:r "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-545:(OI)(CI)RX"
Copy-Item .\preset.json $dir -Force
takeown /F "$dir\preset.json" /A
icacls "$dir\preset.json" /reset
```

The SIDs are language-independent: `S-1-5-32-544` is Administrators, `S-1-5-18` is SYSTEM and
`S-1-5-32-545` is Users. `/inheritance:r` removes the permissions inherited from `%ProgramData%`, where
Users can create files. `takeown /A` makes Administrators the owner, and `icacls /reset` gives the file the
folder's permissions. To check, run
`icacls $dir` and `icacls "$dir\preset.json"`: only Administrators and SYSTEM have `F`, and Users have
`RX` (or `R`). If the folder already existed, check its owner with `(Get-Acl $dir).Owner`.

Example:

```json
{
  "owner": "contoso",
  "repos": [ "web", "api", "mobile" ],
  "branchFilter": [ "main", "release/*" ],
  "muteBots": true,
  "notifyEvents": [ "push", "pull_request", "workflow_dispatch" ],
  "workflowRules": [
    { "pattern": "web/Deploy", "notify": "all" },
    { "pattern": "*/Nightly", "notify": "failures" },
    { "pattern": "docs", "notify": "off" }
  ]
}
```

The [settings reference in the user guide](USER-GUIDE.md#settings-reference) lists every setting. The names in the file are
the property names in `config.json`. Never put tokens in the preset: each user signs in.

## Policies (Group Policy and Intune)

A policy sets a value that users cannot change. RunnerTray reads policies from these registry keys when
it starts and when its settings reload:

- `HKLM\Software\Policies\RunnerTray`: for every user of the PC.
- `HKCU\Software\Policies\RunnerTray`: for one user.

When the same value is in both keys, the HKLM value wins. A value of the wrong type, or a value that
RunnerTray cannot use, is ignored and written to the log.

In Settings, a control that a policy sets is turned off and shows "Set by your organization". The user's
own value stays in `config.json`; when you remove the policy, the user's value comes back.
**Diagnostics** (tray menu) shows "Policies: N set by your organization" and lists each one.

| Value | Type | Meaning |
|---|---|---|
| `AutoUpdate` | DWORD | `1`: install updates automatically. `0`: do not install updates automatically; the tray menu still offers a new version, and the user can install it. |
| `UpdateChannel` | String | `stable`: only stable releases. `beta`: stable releases and pre-releases. |
| `DisableStartWithWindows` | DWORD | `1`: RunnerTray removes its Start with Windows entry and the user cannot turn it on. This wins over `ForceStartWithWindows`. |
| `ForceStartWithWindows` | DWORD | `1`: RunnerTray adds its Start with Windows entry and the user cannot turn it off. RunnerTray must run once to add the entry. |
| `Owner` | String | The GitHub user or organization to watch, for example `contoso`. Empty: the account each user signs in with. Applies to the first github.com account only (see below). |
| `Repos` | String | Repositories to watch, comma-separated, for example `web, api, mobile`. At most 100. Empty: every repository with recent pushes. Applies to the first github.com account only. |
| `AllowedHosts` | Multi-string | The GitHub servers that accounts may use, one host name per line, for example `github.com` and `github.contoso.com` (GitHub Enterprise Server). `https://github.contoso.com/` and a port (`github.contoso.com:8443`) are accepted. Include `github.com` if users may watch github.com accounts. Update checks still go to GitHub Releases on github.com (turn them off with `AutoUpdate`). |
| `FeedAllowed` | DWORD | `1`: the user may turn on the local CCTray feed. `0`: the feed stays off. |
| `Hotkey` | String | The shortcut key that opens the panel, for example `Ctrl+Alt+Shift+R`. Empty: no shortcut. |

### Policies and several accounts

Users can watch up to 5 accounts, on github.com and on GitHub Enterprise Server servers (see
[Several accounts](USER-GUIDE.md#several-accounts) in the user guide).

- **`Owner` and `Repos`** set the **first github.com account** in the user's account list only: the
  account that RunnerTray 1.2 and older had. In that account's Edit window, Owner and Repositories are
  turned off with "Set by your organization". Other github.com accounts and every GitHub Enterprise Server
  account keep the user's own owner and repositories. If the user moves another github.com account to
  the top, the policy moves with it and the first account gets the user's own values back.
- **`AllowedHosts`** applies to every account. Adding an account on another server is refused with
  "Set by your organization: only these servers are allowed: ...". An account that is already in the
  settings (for example from an imported file or a hand-edited `config.json`) is not used: RunnerTray
  sends no request and no token to that server, and the panel shows the same sentence in the account's
  section. Notifications and the panel open pages only on github.com and on the allowed servers of the
  user's accounts.

### Group Policy templates

`packaging/policy/` has the templates:

1. Copy `RunnerTray.admx` to `C:\Windows\PolicyDefinitions`, or to the central store
   (`\\<domain>\SYSVOL\<domain>\Policies\PolicyDefinitions`).
2. Copy `en-US\RunnerTray.adml` to the `en-US` folder there.
3. In the Group Policy Management Editor, go to **Computer Configuration** (HKLM) or
   **User Configuration** (HKCU) > **Administrative Templates** > **RunnerTray**.

**Intune.** Import the ADMX file as a custom template (**Devices > Configuration > Import ADMX**), then
make a configuration profile from it. You can also set the registry values with a PowerShell script or
a remediation.

### Set policies with reg.exe

To try policies on one PC (as administrator):

```powershell
reg add "HKLM\Software\Policies\RunnerTray" /v Owner /t REG_SZ /d contoso /f
reg add "HKLM\Software\Policies\RunnerTray" /v AutoUpdate /t REG_DWORD /d 0 /f
reg add "HKLM\Software\Policies\RunnerTray" /v AllowedHosts /t REG_MULTI_SZ /d "github.com\0github.contoso.com" /f
reg add "HKLM\Software\Policies\RunnerTray" /v Hotkey /t REG_SZ /d "" /f
```

Then restart RunnerTray, or open Settings and save, and look at **Diagnostics**.

## Uninstall silently

Run this in the user's context:

```powershell
& "$env:LOCALAPPDATA\RunnerTray\Update.exe" --uninstall --silent
```

The uninstaller removes the app, the user's saved sign-in, the Start with Windows entry, the cache and
the logs. It keeps the settings file, so a reinstall keeps the user's settings. To also remove the
settings, delete `%APPDATA%\RunnerTray` after the uninstall.

A portable copy (`RunnerTray-win-Portable.zip`) has no uninstaller: stop RunnerTray, then delete its
folder and the data folders below.

## Where RunnerTray keeps its data

| What | Where |
|---|---|
| Program (installed) | `%LOCALAPPDATA%\RunnerTray` |
| Settings | `%APPDATA%\RunnerTray\config.json` (roams with the user profile) |
| Cache, last runs, logs | `%LOCALAPPDATA%\RunnerTray-data` (logs in `logs`) |
| Sign-in | Windows Credential Manager, generic credentials for the user only: `RunnerTray:github` (the first account) and `RunnerTray:account-<id>` (each other account) |
| Start with Windows | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `RunnerTray` |
| Notification registration | `HKCU\Software\Classes\AppUserModelId` and `HKCU\Software\Classes\CLSID` (Windows toasts) |
| Preset for new users | `%ProgramData%\RunnerTray\preset.json` (you create it) |
| Policies | `HKLM\Software\Policies\RunnerTray`, `HKCU\Software\Policies\RunnerTray` |

RunnerTray does not send data anywhere other than GitHub. It keeps no tokens in files.

## Network: proxy and firewall

**Proxy.** RunnerTray uses the Windows proxy settings (**Settings > Network & internet > Proxy**),
including an automatic configuration script (PAC). You do not configure a proxy in RunnerTray. This
covers the GitHub API, the sign-in and updates. When the proxy asks for sign-in, RunnerTray signs in as
the Windows user (integrated Windows authentication: Kerberos or NTLM). A proxy that asks for a
different user name and password is not supported; allow the hosts below for the Windows user, or
without authentication.

**Firewall.** RunnerTray makes only outbound HTTPS connections (TCP port 443):

| Host | Used for |
|---|---|
| `api.github.com` | Runs, runners and the signed-in user (read-only), and update checks on the beta channel |
| `github.com` | Sign-in (device flow), update checks on the stable channel and update downloads (GitHub Releases) |
| `objects.githubusercontent.com`, `release-assets.githubusercontent.com` | Update downloads (GitHub stores release files there) |
| Your GitHub Enterprise Server host | Only when a user adds a GitHub Enterprise Server account |

RunnerTray does not accept connections from other computers. The optional CCTray feed listens on the
loopback address (`127.0.0.1`) only, so other PCs cannot reach it; the `FeedAllowed` policy can turn it
off. On a PC that several users share at the same time (Remote Desktop Session Host, Azure Virtual
Desktop), every user of that PC can read each other's feed: set `FeedAllowed` to `0` there. The Docker runner check talks to the local Docker engine only.
