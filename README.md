<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/lockup-horizontal-reversed.png">
    <img src="assets/lockup-horizontal.png" alt="RunnerTray" width="360">
  </picture>
</p>
<h1 align="center">GitHub Actions status in your Windows system tray</h1>

<p align="center">
  <a href="https://github.com/azharudh33n/runner-tray/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/azharudh33n/runner-tray?label=release"></a>
  <a href="https://github.com/azharudh33n/runner-tray/releases"><img alt="Latest pre-release" src="https://img.shields.io/github/v/release/azharudh33n/runner-tray?include_prereleases&label=beta"></a>
  <a href="https://github.com/azharudh33n/runner-tray/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/azharudh33n/runner-tray/total"></a>
  <a href="https://github.com/azharudh33n/runner-tray/actions/workflows/build.yml"><img alt="Build" src="https://github.com/azharudh33n/runner-tray/actions/workflows/build.yml/badge.svg"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/github/license/azharudh33n/runner-tray"></a>
  <img alt="Windows 10 1809+ and 11" src="https://img.shields.io/badge/Windows-10%201809%2B%20%7C%2011-0078D4">
  <img alt="x64 and ARM64" src="https://img.shields.io/badge/arch-x64%20%7C%20ARM64-555">
</p>

<p align="center">
  <a href="https://runnertray.wx8.org/download"><b>Download for Windows</b></a> ·
  <a href="docs/USER-GUIDE.md">User guide</a> ·
  <a href="https://runnertray.wx8.org/">Website</a> ·
  <a href="CHANGELOG.md">Changelog</a>
</p>

![RunnerTray panel with GitHub Actions runs above the Windows taskbar](docs/hero.png)

RunnerTray is a free, open-source GitHub Actions monitor for Windows. It lives in the system tray.
It shows your running, queued and failed workflow runs and the state of your self-hosted runners.
When a build fails, it shows a notification. You do not need to keep the Actions tab open.

## Why RunnerTray

- **Runs and runners in one place.** Workflow runs, the self-hosted runners of your organization,
  and runner containers in Docker on your PC, in one tray icon.
- **Read-only sign-in.** Sign in with GitHub in under a minute. The RunnerTray GitHub App can read,
  but it cannot change code, settings or runs.
- **Accessible and translated.** Built to WCAG 2.2 AA, with full keyboard access and screen reader
  names. Available in English, German, Spanish, French and Japanese.

## Features

**Runs**
- A tray icon that shows the state with a shape and a color: check, play, cross, exclamation mark
  or dash.
  ([The tray icon](docs/USER-GUIDE.md#the-tray-icon))
- Recent runs with live timers, the estimated time left, and since which run a workflow fails. Open a
  run to see its jobs, the failed step and the logs. ([The panel](docs/USER-GUIDE.md#the-panel))
- Search, grouping by repository or status, compact rows, and filters for branches and your own
  runs. ([Settings reference](docs/USER-GUIDE.md#settings-reference))

**Notifications**
- Notifications when a run fails, is fixed or fails again, with **Open run**, **Open logs** and
  **Mute workflow** buttons. ([Notifications and rules](docs/USER-GUIDE.md#notifications-and-rules))
- Rules per workflow, mute people and bots, choose run events, and pause for 1 hour or until
  tomorrow. ([Rules per workflow](docs/USER-GUIDE.md#rules-per-workflow))

**Runners**
- Runner health: alerts when a runner is offline, when a job waits too long for a runner, or when a
  runner container on your PC stops. ([Runner health](docs/USER-GUIDE.md#runner-health))
- Self-hosted runners of your organization and runner containers on this PC.
  ([Runner containers on this PC](docs/USER-GUIDE.md#runner-containers-on-this-pc))

**Accounts and teams**
- Up to 5 accounts, on github.com and GitHub Enterprise Server 3.x.
  ([Several accounts](docs/USER-GUIDE.md#several-accounts),
  [GitHub Enterprise Server](docs/USER-GUIDE.md#github-enterprise-server))
- My pull requests: the checks of your open pull requests, and reviews that wait for you. Off by
  default. ([My pull requests](docs/USER-GUIDE.md#my-pull-requests))
- A team screen for a shared monitor, and a local CCTray feed for other build monitors.
  ([Team screen](docs/USER-GUIDE.md#team-screen), [CCTray feed](docs/USER-GUIDE.md#cctray-feed))
- Export and import settings to share a watch list with your team.
  ([Share settings](docs/USER-GUIDE.md#share-settings-with-your-team))

**Windows**
- Light and dark themes that follow Windows, and Windows high contrast.
  ([Accessibility](docs/USER-GUIDE.md#accessibility))
- Automatic updates, a beta channel, Start with Windows, and a shortcut key (Ctrl+Alt+Shift+R).
  ([Install and updates](docs/USER-GUIDE.md#install-and-updates))
- For IT: silent install, Intune, default settings and Group Policy. ([Admin guide](docs/ADMIN.md))

## Install

**System requirements:** Windows 10 version 1809 or later, or Windows 11. x64 or ARM64 processor.
No administrator rights.

Download from the [latest release](https://github.com/azharudh33n/runner-tray/releases/latest):

| Package | x64 | ARM64 (for example Snapdragon) |
|---|---|---|
| Installer | [`RunnerTray-win-Setup.exe`](https://github.com/azharudh33n/runner-tray/releases/latest/download/RunnerTray-win-Setup.exe) | [`RunnerTray-win-arm64-Setup.exe`](https://github.com/azharudh33n/runner-tray/releases/latest/download/RunnerTray-win-arm64-Setup.exe) |
| Portable zip | [`RunnerTray-win-Portable.zip`](https://github.com/azharudh33n/runner-tray/releases/latest/download/RunnerTray-win-Portable.zip) | [`RunnerTray-win-arm64-Portable.zip`](https://github.com/azharudh33n/runner-tray/releases/latest/download/RunnerTray-win-arm64-Portable.zip) |

- **Installer:** installs for your Windows user only and adds RunnerTray to the Start menu. Then
  RunnerTray starts and opens the welcome window, which is the setup step: sign in, choose what to
  watch, and choose **Start RunnerTray when I sign in to Windows** (on by default).
- **Portable zip:** extract it to a folder and run `RunnerTray.exe`.
- **Updates:** both update themselves from GitHub Releases. To get pre-releases, set **Get updates
  from** to **Beta** in **Settings > General**.
- **winget** (coming soon): `winget install RunnerTray.RunnerTray`. The package is not in the winget
  catalog yet.
- **Checksums:** each release has `SHA256SUMS.txt`.

> **Windows SmartScreen:** RunnerTray is not code-signed yet. The first time, Windows can show
> "Windows protected your PC". Select **More info**, then **Run anyway**. The
> [Release workflow](https://github.com/azharudh33n/runner-tray/actions/workflows/release.yml)
> builds every download from this source code.

To try RunnerTray without a GitHub account, run `RunnerTray.exe --demo`.

## Quick start

1. Install RunnerTray and start it. The icon appears in the tray. If you cannot see it, look behind
   the `^` arrow.
2. In the welcome window, select **Sign in with GitHub…**. Copy the code, paste it on the GitHub
   page, and select **Authorize**.
3. Choose your account or an organization to watch.
4. Keep **Start RunnerTray when I sign in to Windows (recommended)** selected, so RunnerTray is
   there after every restart. Then select **Done**. Left-click the tray icon to open the panel.

If you updated from an older version and Start with Windows is off, RunnerTray asks once with a
notification. See [Start with Windows](docs/USER-GUIDE.md#start-with-windows).

For organization repositories, single sign-on and GitHub Enterprise Server, see
[First start and sign-in](docs/USER-GUIDE.md#first-start-and-sign-in).

## Screenshots

| Dark theme | Light theme |
|---|---|
| <img src="docs/popup.png" alt="The RunnerTray panel in the dark theme: summary, jobs on this PC, and recent runs" width="400"> | <img src="docs/popup-light.png" alt="The RunnerTray panel in the light theme, with runs grouped by repository" width="400"> |
| **Several accounts** | **German** |
| <img src="docs/popup-accounts.png" alt="The RunnerTray panel with two accounts, each in its own section" width="400"> | <img src="docs/popup-de.png" alt="The RunnerTray panel in German" width="400"> |
| **Notification** | **Settings** |
| <img src="docs/notification.png" alt="Notification for a failed run" width="400"> | <img src="docs/settings.png" alt="Settings window" width="400"> |

The screenshots use made-up demo data.

## Comparison

| | RunnerTray | Gitify | CCMenu 2 | CatLight | gh CLI |
|---|---|---|---|---|---|
| Platform | Windows | Windows, macOS, Linux | macOS | Windows, macOS, Linux | Terminal, any OS |
| What it watches | GitHub Actions runs and runners | Notifications from GitHub and other forges | Builds on GitHub Actions, GitLab and CCTray feeds | Builds on many CI systems (Azure DevOps, Jenkins, GitLab and more) | Everything on GitHub, when you ask |
| Self-hosted runner status | Yes, with alerts | No | No | Not documented | With `gh api` |
| Re-run or cancel a run | No (read-only) | No | No | No | Yes |
| License | MIT | MIT | Apache-2.0 | Commercial | MIT |

Choose another tool when you need it on macOS or Linux, for other CI systems, or to change runs.
RunnerTray is for Windows users who watch GitHub Actions and self-hosted runners.

## FAQ

**Is RunnerTray free?**
Yes. It is free and open source under the MIT license.

**What can RunnerTray see in my GitHub account?**
Only what it needs, read-only: Actions, metadata and self-hosted runners. For My pull requests, also
pull requests and checks. It cannot change code, settings or runs.

**Does it use up my API rate limit?**
No. It sends one request at a time. Unchanged data comes back as "304 Not Modified" and does not
count against the limit. See [How RunnerTray uses the GitHub API](docs/USER-GUIDE.md#how-runnertray-uses-the-github-api).

**Does RunnerTray send telemetry?**
No. It talks only to GitHub, to your GitHub Enterprise Servers, and to Docker on your PC when you
turn that on. See [PRIVACY.md](PRIVACY.md).

**How do I uninstall it?**
Right-click the tray icon, then select **Uninstall RunnerTray…**, or use **Settings > Apps** in
Windows. See [Uninstall](docs/USER-GUIDE.md#uninstall).

## Documentation

- [User guide](docs/USER-GUIDE.md): every feature, setting and message
- [Admin guide](docs/ADMIN.md): silent install, Intune, default settings, Group Policy
- [Translating RunnerTray](docs/TRANSLATION.md): fix a translation or add a language
- [Privacy](PRIVACY.md) and [Security](SECURITY.md)
- [Roadmap](docs/ROADMAP.md) and [Changelog](CHANGELOG.md)

## Contributing

Bug reports, ideas, translations and code are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md) for
the build, the tests and the rules for code. Everyone follows the
[Code of Conduct](CODE_OF_CONDUCT.md). Ask questions in
[Discussions](https://github.com/azharudh33n/runner-tray/discussions).

## License and trademarks

The source code is open source under the [MIT license](LICENSE).

The RunnerTray name and logos are trademarks of the RunnerTray project. The MIT license does not
cover them. You may use them to refer to RunnerTray and in unchanged copies of official releases. A
fork or changed version needs its own name and logo. See [TRADEMARKS.md](TRADEMARKS.md), the
[brand guidelines](docs/brand/README.md) and the
[third-party notices](THIRD-PARTY-NOTICES.md).

RunnerTray is not affiliated with GitHub, Inc. GitHub and GitHub Actions are trademarks of GitHub,
Inc.
