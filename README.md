<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/lockup-horizontal-reversed.png">
    <img src="assets/lockup-horizontal.png" alt="RunnerTray" width="360">
  </picture>
</p>
<h1 align="center">GitHub Actions status in your Windows system tray</h1>

<p align="center">
  <a href="https://github.com/azharudh33n/runner-tray/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/azharudh33n/runner-tray?label=release"></a>
  <a href="https://github.com/azharudh33n/runner-tray/actions/workflows/build.yml"><img alt="Build" src="https://github.com/azharudh33n/runner-tray/actions/workflows/build.yml/badge.svg"></a>
  <a href="https://github.com/azharudh33n/runner-tray/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/azharudh33n/runner-tray/total"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/github/license/azharudh33n/runner-tray"></a>
  <img alt="Windows 10 and 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4">
  <img alt="WCAG 2.2 AA" src="https://img.shields.io/badge/accessibility-WCAG%202.2%20AA-2ea44f">
</p>

<p align="center">
  <a href="https://runnertray.wx8.org/download"><b>Download for Windows</b></a> ·
  <a href="https://runnertray.wx8.org/">Website</a> ·
  <a href="#sign-in">Sign in</a> ·
  <a href="#accessibility">Accessibility</a>
</p>

![RunnerTray panel with GitHub Actions runs above the Windows taskbar](docs/hero.png)

**RunnerTray** is a free, open-source **GitHub Actions monitor for Windows**. It lives in the
system tray and shows your **running, queued and failed workflow runs**, the status of your
**self-hosted runners**, and a **desktop notification when a build fails**, so you stop
refreshing the Actions tab. It works with personal accounts and organizations, signs in with
GitHub in under a minute, and uses read-only access.

The screenshots use made-up demo data (`RunnerTray.exe --demo`).

## Features

- **Tray icon that shows the state with a shape and a colour.** Check: all
  passing. Play: jobs running. Cross: the latest run of a workflow failed.
  Exclamation mark: GitHub cannot be reached.

  ![Tray icon states](docs/tray-states.png)

- **Recent runs** across all your repositories (or a list you choose), with
  repository, workflow, branch, trigger, author, and age. Running jobs show a
  live timer and the estimated time left. Hover a run to see its commit message or pull request
  title and, for a failing workflow, who broke it. Click a run to see its jobs, the failed step,
  and links to the logs and to the run on GitHub. You can hide passing runs in **Settings**.
- **My pull requests** below Recent runs: your open pull requests with the state of their checks
  (failing, running, ready to merge) and the name of the failing check, and the pull requests that
  wait for your review. Click one, or press Enter, to open it; Ctrl+Enter opens the failing check.
  RunnerTray notifies you when your pull request's checks fail or turn green, and when someone
  asks for your review. Turn it off in **Settings > Watch**.
- **Self-hosted runners** of an organization: online, busy, or offline, with
  their labels.
- **This machine:** if your runners run in Docker containers on this PC,
  RunnerTray shows which repository and job each container is running, with a
  live timer.
- **Notifications** when a run fails, is fixed, or is still failing (optional: when a run starts or
  passes). Several events in one refresh come as one notification. Click it to open the run, or
  use its buttons: **Open run**, **Open logs** (the failed job's logs) and **Mute workflow**. Mute
  workflows, people and bots (such as dependabot), or choose which run events notify, in
  **Settings**. Right-click the icon, then **Notifications** to pause for 1 hour or until
  tomorrow. RunnerTray stays quiet while a full-screen app or presentation runs; Windows Do Not
  Disturb also applies. If RunnerTray is closed when you click a button, Windows starts it and
  RunnerTray then does what you clicked.

  ![Notification for a failed run](docs/notification.png)

- **Sign in with GitHub** in under a minute: no terminal, no token to create.
- **Settings** and **Diagnostics** windows, automatic updates, and **Start with Windows**.

<img src="docs/popup.png" alt="The RunnerTray panel in the dark theme: summary, jobs on this machine, and recent runs" width="400">
<img src="docs/popup-light.png" alt="The RunnerTray panel in the light theme, with runs grouped by repository" width="400">

## Accessibility

RunnerTray follows [WCAG 2.2](https://www.w3.org/TR/WCAG22/) level AA where it
applies to a desktop app.

| WCAG | What RunnerTray does |
|---|---|
| 1.4.1 Use of colour | Every status has a shape (check, cross, play, clock, dash, exclamation mark) and words, not only a colour. |
| 1.4.3 Contrast (minimum) | All text has a contrast ratio of at least 4.5:1, in the dark and the light theme. Body text is about 16:1, secondary text 6.1:1. A unit test checks every colour pair. |
| 1.4.11 Non-text contrast | Status badges, their shapes, the search box border and the focus ring have at least 3:1 against the background. |
| 1.4.4 Resize text | Follows **Settings > Accessibility > Text size** (up to 225%) and display scaling. |
| 1.4.10 Reflow | The summary line wraps when the text does not fit. |
| Windows high contrast | In high contrast mode (contrast themes), RunnerTray uses your system colours, whatever the Theme setting. |
| 2.1.1 Keyboard | Everything works with the keyboard (see [Keyboard](#keyboard)). |
| 2.4.3, 2.4.7 Focus order and focus visible | Focus moves top to bottom and has a clear ring. |
| 4.1.2 Name, role, value | Each row tells screen readers its status, repository, workflow, branch, and time, for example "Failed. atlas-mobile, Android release. release/3.2, push, jlee. 8m ago". |
| 2.2.2 Pause, stop, hide | Nothing flashes or animates. Only the timers count up. |
| 4.1.3 Status messages | Problems and sign-in progress are announced to screen readers. |

Every build runs [Axe.Windows](https://github.com/microsoft/axe-windows) on the panel, Settings, Sign in, and Diagnostics windows (0 errors required), and UI Automation tests that read every row the way a screen reader does.

### Keyboard

| Key | Action |
|---|---|
| Ctrl+Alt+Shift+R | Open or close the panel from anywhere (change or turn off in **Settings**) |
| Win+B, then arrow keys | Move to the RunnerTray icon in the tray |
| Shift+F10 or the Menu key | Open the menu, then select **Open** |
| Tab, Shift+Tab, Up, Down | Move between runs |
| Enter or Space | Show or hide the jobs of the selected run; on a runner, open it on GitHub |
| Ctrl+Enter | Open the selected run on GitHub without showing its jobs |
| Ctrl+F | Search the recent runs by repository, workflow, branch, actor or commit text; Down moves to the first match |
| F5 | Refresh now |
| Esc | Clear and close the search; when there is no search, close the panel |

## Install

1. Download `RunnerTray-win-Setup.exe` from the [latest release](../../releases/latest).
   On an ARM64 PC (for example Snapdragon), download `RunnerTray-win-arm64-Setup.exe` instead.
2. Run it. RunnerTray installs for your Windows user only (no administrator rights),
   adds itself to the Start menu, and starts. The icon appears in the tray. Windows can
   hide new tray icons behind the `^` arrow; drag the icon onto the taskbar to keep it
   in view.
3. The welcome window opens (see [First start](#first-start)).

RunnerTray updates itself from GitHub Releases. Turn this off in **Settings**. To try new versions
early, set **Get updates from** to **Beta** in **Settings**: RunnerTray then also installs pre-releases.
After an update, a notification links to what is new.
**Uninstall:** right-click the tray icon, then **Uninstall RunnerTray…**, or use **Settings > Apps >
Installed apps**. Both remove the app, your saved sign-in, Start with Windows, the cache and logs.
From the tray menu you can also remove your settings; Settings > Apps keeps them for a reinstall.

**Portable:** `RunnerTray-win-Portable.zip` (ARM64: `RunnerTray-win-arm64-Portable.zip`). Extract it anywhere and run `RunnerTray.exe`. It updates
itself too. To remove it, right-click the tray icon, select **Remove RunnerTray…**, then delete the folder.

**winget** (coming soon): `winget install RunnerTray.RunnerTray`. The package is not in the winget
catalog yet; until then, use the installer above.

**Windows SmartScreen:** RunnerTray is not code-signed yet, so Windows may show
"Windows protected your PC" the first time. Select **More info**, then **Run anyway**.
You can check the download against the build log of the
[Release workflow](../../actions/workflows/release.yml), which builds it from this
source code.

Try it without a GitHub account: `RunnerTray.exe --demo`.

**IT administrators:** see the [admin guide](docs/ADMIN.md) for a silent install, deployment with
Intune, Configuration Manager or winget, default settings for new users (`preset.json`), and Group Policy
templates for settings that users cannot change.

## First start

After a new install, and on the first start of a portable copy, a small welcome window opens:

1. **Sign in.** Select **Sign in with GitHub…** (see [Sign in](#sign-in)). If the GitHub CLI is
   signed in, you can select **Use the GitHub CLI sign-in** instead.
2. **Choose what to watch.** **Watch** lists your account and your organizations, and says
   where RunnerTray is installed. You can also type repository names. Empty: every repository
   with recent pushes.
3. **Start with Windows.** The check box says "on" or "off".

Select **Done** to save and open the panel, or **Skip** to keep the default settings. You can
change everything later in **Settings**.

## Sign in

<img src="docs/sign-in.png" alt="Sign in with GitHub window with a one-time code" width="420">

1. Click **Sign in with GitHub** in the panel (or right-click the icon, then **Sign in with GitHub**).
2. Select **Copy code and open GitHub**, paste the code on the GitHub page, and select **Authorize**.
3. To see an organization's repositories, select **Install** in the panel when RunnerTray
   asks, and choose the organization. An organization owner may have to approve it.

RunnerTray uses the [RunnerTray GitHub App](https://github.com/apps/runnertray). It can only
read, never change anything:

| Permission | Access | Used for |
|---|---|---|
| Actions | Read | Workflow runs |
| Metadata | Read | Repository names (required by GitHub) |
| Self-hosted runners (organization) | Read | Runner status; organization admins only |
| Pull requests | Read | **My pull requests**: the head commit of your pull requests |
| Checks | Read | **My pull requests**: the checks of that commit |

If your sign-in or token does not have "Pull requests: read" or "Checks: read", the panel says so
once ("Pull requests need the ... permission") and RunnerTray stops reading pull requests until you
change a setting. Runs are not affected. With a fine-grained token, add both permissions to it; or
turn off **Show my pull requests** in Settings.

Your sign-in is saved in Windows Credential Manager (encrypted for your Windows user) and
renewed automatically for up to 6 months. To sign out, right-click the icon, then
**Sign out**. To remove the access completely, also revoke it in
[GitHub > Settings > Applications](https://github.com/settings/apps/authorizations).

**Already use the GitHub CLI?** RunnerTray uses your `gh auth login` automatically if you have
not signed in, and also a `GITHUB_TOKEN` environment variable. For an organization's runner
list with the CLI, run `gh auth refresh -h github.com -s admin:org`.

## Several accounts

RunnerTray watches up to 5 accounts at the same time, for example a personal account on github.com
and a work account on GitHub Enterprise Server. Each account has a server, an owner, repositories
and its own filters (branches, only my runs, pinned repositories).

1. Right-click the icon, then **Settings**. On the **Watch** tab, select **Add…**.
2. Type a **Name** (for example "Work"), the **Server** (`github.com` or your server's address)
   and the **Owner**. Select **OK**, then **Save**.
3. The panel shows **Sign in** for the new account. Select it.

With more than one account, the panel has one section for each account, with its name, owner and
summary. The tray icon shows the worst state of all accounts, and its tooltip names each account.
Notifications start with the account name, for example "Work: billing-core failed". With one
account, RunnerTray looks as before.

Each account has its own sign-in in Windows Credential Manager. The first account keeps the sign-in
of RunnerTray 1.2, so you stay signed in after the update. To sign out of one account, right-click
the icon, then **Accounts** and the account. Removing an account in Settings also removes its
sign-in. Uninstalling RunnerTray removes the sign-ins of every account.

The first github.com account also uses the GitHub CLI sign-in and `GITHUB_TOKEN`, as before. Other
github.com accounts use only their own **Sign in with GitHub**, so they never show the first
account's data. Accounts are refreshed one after another, never at the same time, and each has its
own rate limit.

## GitHub Enterprise Server

RunnerTray works with GitHub Enterprise Server 3.x. Add an account with your server's address
(Settings > Watch > **Add…**, or **Add a GitHub Enterprise Server account** in the welcome window).
RunnerTray uses the REST API at `https://SERVER/api/v3/`.

The RunnerTray GitHub App exists on github.com only. To sign in to your server, choose one of these
ways in the **Sign in** window:

| Way | How |
|---|---|
| GitHub CLI | Run `gh auth login --hostname SERVER`. RunnerTray uses `gh auth token --hostname SERVER`. |
| Personal access token | Create a token on your server and paste it. It is saved in Windows Credential Manager and never in the settings file. |
| Your administrator's app | An administrator registers a GitHub App or OAuth app on the server with device flow turned on, and gives you its client ID. Type it in **Client ID** (Settings > Watch > **Edit…**). Then **Sign in with GitHub** works as on github.com. |

A token needs read-only access. RunnerTray never changes anything:

| Token | Permissions |
|---|---|
| Fine-grained | Repository: **Actions: read**, **Metadata: read** (and **Pull requests: read**, **Checks: read** for My pull requests). Organization: **Self-hosted runners: read**, only to see the organization's runners. |
| Classic | `repo` (to read private repositories and their runs), and `admin:org` only to see the organization's runners. |

Links in the panel and in notifications open only pages on github.com and on the servers of your
accounts.

## Organizations and single sign-on

If your organization's repositories do not show, the panel says why and offers the fix:

| Message | Cause | Fix |
|---|---|---|
| Your organization *X* uses single sign-on. Authorize RunnerTray for *X*. | The organization uses SAML single sign-on, and your sign-in is not authorized for it yet. | Select **Authorize**. GitHub opens the single sign-on page of *X*. Sign in there, then wait for the next refresh. |
| Install RunnerTray on *X* to see its repositories. | The RunnerTray GitHub App is not installed on *X*. | Select **Install** and choose *X*. An organization owner may have to approve it. |
| RunnerTray can see *N* of *M* repositories in *X*. Choose more. | The app is installed on selected repositories only. | Select **Choose repositories**. GitHub opens the installation settings of *X*. Add repositories, or select **All repositories**. |
| Your token cannot read *X*. Give it the "Actions: read" permission. | A fine-grained token or `GITHUB_TOKEN` does not have the permission that GitHub names. | Select **How to fix** and add the permission to the token, or use **Sign in with GitHub**. |
| Only organization owners can see self-hosted runners. | GitHub shows an organization's runners to its owners only. | Nothing to fix. Runs still show. Ask an owner if you need the runner list. |

**Diagnostics** (right-click the icon) has an **Access** line: who is signed in, if RunnerTray
found an installation on the owner, and if single sign-on is needed.

## Use

| Action | Result |
|---|---|
| Left-click the tray icon | Open or close the panel (keyboard: see [Keyboard](#keyboard)) |
| Click a run | Open the run on GitHub |
| Click a pull request in **My pull requests**, or press Enter | Open the pull request. Ctrl+Enter opens its failing check. Click the section header to show or hide the section; RunnerTray remembers it. |
| Click a busy runner on this machine | Open the repository's Actions page |
| **Refresh** (circle arrow) in the panel, or F5 | Refresh now |
| **⚙** in the panel | Open Settings |
| **Search** (magnifier) in the panel, or Ctrl+F | Show only the runs that match the text you type. Screen readers say how many runs match. |
| Esc, or click elsewhere | Close the panel |
| Right-click the tray icon | Menu: refresh, sign in or out, open in GitHub, settings, diagnostics, notifications, "Start with Windows: on" or "off", update, exit |

When something is wrong, a message at the top of the panel says what and offers the fix:

| Message | What RunnerTray does |
|---|---|
| Sign in to GitHub | **Sign in with GitHub** button |
| Install RunnerTray on an organization | **Install** button |
| Single sign-on, some repositories, missing permission | **Authorize**, **Choose repositories** or **How to fix** button (see [Organizations and single sign-on](#organizations-and-single-sign-on)) |
| Offline | Shows the last data with its time; tries again with growing pauses, and at once when the network returns |
| GitHub rate limit reached | Waits until GitHub allows requests again |
| GitHub is having problems | Keeps trying; **GitHub status** button |
| The settings file has an error | Uses default settings until you fix it; **Open settings** button |

## Settings

<img src="docs/settings.png" alt="Settings window" width="420">

Right-click the icon, then **Settings**. The settings are on four tabs: **Watch**, **Runners**,
**Notifications** and **General** (Ctrl+Tab moves between them). Changes apply at once. The settings are saved in
`%APPDATA%\RunnerTray\config.json`; if you edit that file by hand, RunnerTray reloads it.

| Setting | Default | Meaning |
|---|---|---|
| Accounts | one github.com account | Up to 5 accounts, each with the settings below marked *(account)*. **Add…**, **Edit…**, **Remove**, **Move up** and **Move down** on the Watch tab. See [Several accounts](#several-accounts). |
| Name *(account)* | the owner | Shown in the panel section and in notifications, for example "Work". |
| Server *(account)* | github.com | `github.com`, or the address of your GitHub Enterprise Server. See [GitHub Enterprise Server](#github-enterprise-server). |
| Owner *(account)* | you | GitHub user or organization to watch. |
| Repositories *(account)* | all | Names to watch. At most 100: each repository costs one request per refresh. Empty: every repository with a push in the last *Look back* days (at most 40). |
| Branches *(account)* | all | Only runs on these branches, comma-separated. `*` matches any text, for example `main, release/*`. Applies to the list, the tray icon and notifications. At most 50. |
| Only my runs *(account)* | off | Only runs you started. Applies to the list, the tray icon and notifications. With this setting or one exact branch name, GitHub filters the runs, so the list stays full. |
| Pinned repositories *(account)* | none | Runs of these repositories come first in the list. Nothing is hidden. At most 50. |
| Client ID *(account)* | none | GitHub Enterprise Server only: the client ID of an app your administrator registered, for **Sign in with GitHub**. |
| Look back (days) | 2 | How far back to look for active repositories. |
| Runs shown | 15 | Number of runs in the panel, per account. |
| Hide passing runs | off | Leave passing runs out of the list. The summary line still counts them. |
| Show my pull requests | on | Show **My pull requests** below Recent runs: your open pull requests with their checks, and the ones that wait for your review. Read at most every 2 minutes. |
| Notify about my pull requests | on | Notify when your pull request's checks fail or turn green ("Ready to merge"), and when someone asks for your review. Once per change. |
| Refresh when idle | 60 s | While runs are active, RunnerTray refreshes every 15 s. After 30 quiet minutes, every 5 minutes. |
| Self-hosted runners | on | Show the organization's runners (organization admins only). |
| Runner name contains | all | Only show runners whose name contains this text. |
| Docker label on this PC | off | Label of runner containers on this PC, for example `ci-job=build-box`. Turns on **This machine**. |
| Runner work folder | `/actions-runner/_work` | Work folder inside those containers. |
| Alert when a runner is offline for more than | on, 5 minutes | A self-hosted runner that was online is offline for longer than this. See [Runner health](#runner-health). |
| Alert when a job waits for a runner more than | on, 10 minutes | A queued run waits for a runner for longer than this. |
| Alert when a runner container on this PC stops | on | A runner container stops before its job finished on GitHub. Needs the Docker label. |
| Notifications | failed, fixed, still failing | Notify when a run fails, is fixed (passes after a failure of the same workflow and branch), fails again, passes, or starts. |
| Run events | all | Which run events notify: Push, Pull request, Schedule, Manual (`workflow_dispatch`) and Other (every other event). |
| Play a sound | off | Play the Windows notification sound with a notification. |
| Mute workflows | none | No notifications for these. Comma-separated: `repo`, `owner/repo` or `repo/Workflow name`. Put a name that has a comma in double quotes, for example `"web/Build, test"`; Settings does this for you. Case does not matter. **Mute workflow** on a notification adds to this list. At most 100. |
| Rules per workflow | none | **Rules per workflow…** on the Notifications tab. Each rule has a pattern (`owner/repo/Workflow name`, `repo/Workflow name`, `*/Workflow name`, `owner/repo` or `repo`) and **Use my settings**, **Every result** (started, failed, failed again, fixed and passed), **Failures only** (failed, failed again and fixed) or **Off**. The most specific pattern wins; for equal patterns, the first in the list (a muted workflow wins over a rule of the same pattern type). Mute people, Mute bots, Run events, a pause and Windows Do Not Disturb still apply. **Add muted workflows as rules** in the dialog moves the Mute workflows list into rules. At most 100. |
| Mute people | none | No notifications for runs started by these GitHub logins, comma-separated. Their runs still show in the panel. At most 50. |
| Mute bots | off | No notifications for runs started by bot accounts (logins that end in `[bot]`, for example `dependabot[bot]`). |
| Shortcut key | Ctrl+Alt+Shift+R | Opens or closes the panel from anywhere. If another app uses it, RunnerTray says so once; pick another or Off. |
| Theme | System | Panel colours. **System** follows **Settings > Personalization > Colors > Choose your app mode** and changes when Windows does; or **Light** or **Dark**. High contrast mode always uses your system colours. |
| Group runs by | None | Headers in Recent runs: by **Repository** (in list order) or by **Status** (failed, running, queued, passed, cancelled). |
| Compact rows | off | Smaller rows, one line per run. |
| Language | System | The language of RunnerTray: **System** follows the Windows display language, or English, Deutsch, Español, Français or 日本語. Applies after a restart. See [Languages](#languages). |
| Start with Windows | on (installer), off (portable) | Start RunnerTray when you sign in to Windows. If you turn RunnerTray off in Task Manager's Startup tab, RunnerTray shows that and you can turn it back on. |
| Install updates automatically | on | Installer and portable zip from a release. |
| Get updates from | Stable releases | Update channel. **Beta** also installs pre-releases. A change applies at the next update check. Installer and portable zip only. |
| Export settings, Import settings | | Share the watch list, filters and notification rules as a file. See [Share settings with your team](#share-settings-with-your-team). |
| Team screen monitor | Main display | The display the [team screen](#team-screen) fills. |
| Share status as a CCTray feed on this PC | off | Serve the status at `http://127.0.0.1:8452/cctray.xml` for other build monitors on this PC. See [CCTray feed](#cctray-feed). |
| Port | 8452 | Port of the CCTray feed, 1024 to 65535. Select the address under it to copy it. |

If your organization sets a setting with a policy, Settings shows it turned off with "Set by your
organization", and **Diagnostics** lists the policies. See the [admin guide](docs/ADMIN.md#policies-group-policy-and-intune).

### Share settings with your team

To give your team the same watch list, filters and notification rules:

1. In **Settings > General**, select **Export settings…** and save the file.
2. Share the file, for example in your repository or team chat.
3. Each person selects **Import settings…** and chooses the file. RunnerTray shows what changes
   and asks before it imports. The new settings apply at once.

The accounts (server, owner, repositories and filters) are in the file without your sign-in. When
you import, an account on the same server as one of yours keeps your sign-in; another account asks
you to sign in.

The file never contains your sign-in or tokens. Personal settings stay on each PC: shortcut key,
refresh interval, updates, a notification pause, sound, theme, grouping, compact rows, language, the team screen
monitor and the CCTray feed. The Docker label and work folder are in the
file only if you select **Include Docker settings when exporting**. Lists longer than the limits in
the table above are cut, and the import says so first, for example "500 repositories; only the first
100 are kept". Settings that a version of
RunnerTray does not know are ignored, so the file also works across versions.

### Runner health

RunnerTray tells you when runners have a problem, before anyone opens GitHub. The panel shows a
summary of the self-hosted runners per label, for example "linux-x64: 3 busy, 1 idle, 1 offline",
and how many runs wait too long for a runner. A notification comes when:

- a self-hosted runner that was online is offline for more than 5 minutes, and again once when it
  is back online;
- a run waits for a runner for more than 10 minutes. RunnerTray then reads the run's jobs once
  (one request) to name the labels it waits for. Runs that wait for an approval are not counted;
- a runner container on this PC stops before its job finished. A minute after the container stops,
  RunnerTray checks the job on GitHub (at most one request). A job that passed, failed at a step
  or was cancelled gives no alert, so ephemeral runners that exit after each job stay quiet.

Each problem gives one notification, never at start-up. The pause and quiet rules of other
notifications apply. Change the limits on the **Runners** tab of **Settings**.

### Runner containers on this PC

If you run GitHub Actions runners in Docker on the same PC (for example with
[myoung34/docker-github-actions-runner](https://github.com/myoung34/docker-github-actions-runner)),
give the containers a label and enter it in **Docker label on this PC**. RunnerTray reads the
runner log (`Running job: …`) and the checked-out folder to show the repository and job,
every 5 seconds. Docker must be on your `PATH`.

### Team screen

The team screen is a big view of the builds for a monitor that the whole team can see. Right-click
the icon, then **Team screen**. It fills the display you choose in **Settings > General > Team screen
monitor**.

- One tile for each watched workflow: the latest run on the default branch (`main`, `master` or
  `trunk`) first, then other branches if there is room. Each tile shows the status in words and as
  a shape, never colour alone, with the repository, workflow and branch. A failed run says who broke
  it ("Broken by jlee"). A running run shows the elapsed time and the estimated time left. A
  finished run shows its age.
- Failing tiles come first, then running, then passing. The header shows the counts and the runner
  health (busy, idle and offline).
- The text grows with the window. The light, dark and high contrast themes apply.
- **F11** switches full screen on and off, **Esc** leaves full screen, **Alt+F4** closes. **Tab** and
  the arrow keys move between tiles; **Enter** opens the run on GitHub. While the team screen is full
  screen, the display does not go to sleep.

The team screen shows the data RunnerTray already has. It makes no extra GitHub requests.

For a PC that drives a team monitor, start RunnerTray with `RunnerTray.exe --team-screen`. To open the
team screen each time Windows starts, turn on **Start with Windows**, then add ` --team-screen` after
the quoted path of the `RunnerTray` value in
`HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`. RunnerTray keeps the argument when it
updates the entry. If RunnerTray already runs, `RunnerTray.exe --team-screen` opens its team screen.

### CCTray feed

Other build monitors can show what RunnerTray sees. In **Settings > General**, select **Share status
as a CCTray feed on this PC**. RunnerTray then serves:

| Address | Content |
|---|---|
| `http://127.0.0.1:8452/cctray.xml` | The [CCTray format](https://cctray.org/v1/): one `Project` for each repository and workflow, with `activity` (`Sleeping` or `Building`), `lastBuildStatus` (`Success`, `Failure` or `Unknown`), `lastBuildLabel` (the run number), `lastBuildTime` and `webUrl`. |
| `http://127.0.0.1:8452/status.json` | The same projects as JSON for scripts, with the repository, workflow, branch and the runner counts. |

Example:

```xml
<Projects>
  <Project name="northwind-labs/storefront-web: CI" activity="Sleeping" lastBuildStatus="Success"
           lastBuildLabel="1208" lastBuildTime="2026-11-28T14:05:09+01:00"
           webUrl="https://github.com/northwind-labs/storefront-web/actions/runs/1208" />
</Projects>
```

To use the feed:

- **CCTray** (CruiseControl.NET) on this PC: **File > Settings > Build Projects > Add > Add Server**,
  select **Supply a custom HTTP URL**, enter `http://127.0.0.1:8452/cctray.xml`, then choose the
  projects.
- **Nevergreen** running on this PC: on the **Tracking** page, add the feed
  `http://127.0.0.1:8452/cctray.xml` and select the projects.
- **CCMenu** (macOS) and **BuildNotify** (Linux) read the same format, but the feed is on this PC
  only, so they cannot read it from another computer.
- Scripts: `curl http://127.0.0.1:8452/status.json`.

The feed is off by default. It listens on `127.0.0.1` only, so other PCs cannot connect, and it needs
no administrator rights. It answers only `GET` requests for these two addresses (other addresses get
"404 Not Found") and only for the host names `127.0.0.1` and `localhost`, so a web page cannot read it.
It uses the data RunnerTray already has and makes no GitHub requests. Choose another **Port** if 8452
is used by another app; RunnerTray tells you when it cannot use the port. Demo mode never opens the
feed.

## Languages

RunnerTray speaks English, German (Deutsch), Spanish (Español), French (Français) and Japanese (日本語): the panel,
the tray menu, Settings, every dialog and the notifications. It follows the Windows display language; choose
another one in **Settings > General > Language** (it applies when RunnerTray starts again). Words that GitHub
uses, such as workflow, runner and pull request, stay as GitHub writes them.

<img src="docs/popup-de.png" alt="The RunnerTray panel in German" width="400">

The translations are machine-made. If a text is wrong or sounds odd, please correct it: see
[Translating RunnerTray](docs/TRANSLATION.md), which also explains how to add a language.

## How RunnerTray uses the GitHub API

RunnerTray follows GitHub's [REST API best practices](https://docs.github.com/en/rest/using-the-rest-api/best-practices-for-using-the-rest-api):

- One request at a time, never in parallel.
- Conditional requests (ETags). When nothing changed, GitHub answers "304 Not Modified",
  which does not count against your rate limit. Most refreshes cost nothing.
- Obeys `retry-after`, `x-ratelimit-reset`, and `x-poll-interval`; backs off on errors.
- Pauses while your screen is locked or the PC sleeps.
- **My pull requests** has its own timer: at most one read every 2 minutes and at most 25 requests
  per read (2 searches, then the head commit and checks of your pull requests). The checks of a
  commit are read again only when the head commit changed, while checks run, or after 10 minutes.
  The searches have their own GitHub limit (30 a minute). When it is reached, only the searches
  wait; runs still refresh. A pull request that GitHub refuses (for example because of an IP allow
  list) is skipped until it changes.

**Diagnostics** (right-click the icon) shows the rate limit left (and the search limit), the number of requests and
cache hits, and recent errors. **Copy** puts the report on the clipboard for a bug report; it
contains no tokens.

## Privacy

Full details: [PRIVACY.md](PRIVACY.md). Security: [SECURITY.md](SECURITY.md).

RunnerTray talks only to `github.com` and `api.github.com`, to the GitHub Enterprise Servers you add
as accounts, and to your local Docker engine if you turn that on. The optional CCTray feed listens on
`127.0.0.1` only. It sends no telemetry. On your PC it keeps: your sign-ins (Windows Credential
Manager; each token is used only on the server it was made for), settings (`%APPDATA%\RunnerTray`),
and a cache, the last data, and logs (`%LOCALAPPDATA%\RunnerTray-data`). Logs never contain tokens.
Links in the panel and in notifications open only pages on github.com and on your accounts' servers.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) and the [Code of Conduct](CODE_OF_CONDUCT.md). Planned work: [ROADMAP.md](docs/ROADMAP.md).

## Build and test

Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows.

```bash
git clone https://github.com/azharudh33n/runner-tray.git
```

```bash
cd runner-tray
```

```bash
dotnet build RunnerTray.sln -c Release
```

```bash
dotnet test RunnerTray.sln -c Release
```

```bash
dotnet run --project src/RunnerTray -- --demo
```

| Command | Purpose |
|---|---|
| `RunnerTray.exe --demo` | Made-up data, no account needed |
| `RunnerTray.exe --team-screen` | Opens the [team screen](#team-screen) at start |
| `RunnerTray.exe --selftest` | Opens every window once and exits; exit code 0 means OK |
| `RunnerTray.exe --screenshot docs` | Renders the README images from demo data |
| `RunnerTray.exe --screenshot docs --lang de` | Renders `popup-de.png` and `settings-de.png` in one language |
| `RunnerTray.exe --demo --lang de` | Demo in one language for this start: `en`, `de`, `es`, `fr`, `ja`, or `qps-ploc` (pseudo-localization) |

**Tests:** `tests/RunnerTray.Tests` covers the GitHub client, sign-in, settings, and every
failure in the table above with a fake GitHub. `tests/RunnerTray.UiTests` starts the real app
and checks it with UI Automation and Axe.Windows. Both run on every push, with CodeQL.

**Release:** push a tag such as `v1.0.1`. The [Release workflow](.github/workflows/release.yml)
tests, builds the installer and the portable zip with [Velopack](https://velopack.io), and
publishes the GitHub release that installed copies update from.

## Project layout

| Path | Contents |
|---|---|
| `src/RunnerTray.Core/ApiClient.cs` | GitHub REST client: request queue, ETag cache, rate limits, retries |
| `src/RunnerTray.Core/GitHubSource.cs` | Reads runs, repositories and runners |
| `src/RunnerTray.Core/DeviceFlow.cs` | Sign in with GitHub (device flow) |
| `src/RunnerTray.Core/SignedInTokenSource.cs` | Token storage and refresh |
| `src/RunnerTray.Core/PollPolicy.cs` | When to refresh |
| `src/RunnerTray/TrayApp.cs` | Tray icon, scheduling, notifications, menu |
| `src/RunnerTray*/Strings*.resx`, `src/RunnerTray.Core/Lang.cs` | Translated text and the language setting; see [Translating RunnerTray](docs/TRANSLATION.md) |
| `src/RunnerTray/PopupForm.cs` | The panel |
| `src/RunnerTray/SignInForm.cs`, `SettingsForm.cs`, `DiagnosticsForm.cs` | Windows |
| `tests/` | Unit, scenario, UI and accessibility tests |

## License and trademarks

The source code is open source under the [MIT license](LICENSE).

The RunnerTray name and logos are trademarks of the RunnerTray project and are **not** covered by
the MIT license. You may use them to refer to RunnerTray and in unchanged copies of official
releases. A fork or changed version needs its own name and logo. Details:
[TRADEMARKS.md](TRADEMARKS.md) · Brand guidelines and logo files: [docs/brand](docs/brand/README.md) ·
Third-party licences: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)

RunnerTray is not affiliated with GitHub, Inc. GitHub and GitHub Actions are trademarks of GitHub, Inc.