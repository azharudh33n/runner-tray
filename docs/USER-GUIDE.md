# RunnerTray user guide

This guide is for RunnerTray 1.3. It explains every part of the app and every setting. To install
RunnerTray, see [Install](../README.md#install) in the README. IT administrators: see the
[admin guide](ADMIN.md).

The screenshots use made-up demo data (`RunnerTray.exe --demo`).

## Contents

- [Install and updates](#install-and-updates)
- [First start and sign-in](#first-start-and-sign-in)
- [Start with Windows](#start-with-windows)
- [Several accounts](#several-accounts)
- [GitHub Enterprise Server](#github-enterprise-server)
- [Organizations and single sign-on](#organizations-and-single-sign-on)
- [The tray icon](#the-tray-icon)
- [The panel](#the-panel)
- [Notifications and rules](#notifications-and-rules)
- [Runner health](#runner-health)
- [Runner containers on this PC](#runner-containers-on-this-pc)
- [My pull requests](#my-pull-requests)
- [Team screen](#team-screen)
- [CCTray feed](#cctray-feed)
- [Settings reference](#settings-reference)
- [Share settings with your team](#share-settings-with-your-team)
- [Languages](#languages)
- [Accessibility](#accessibility)
- [How RunnerTray uses the GitHub API](#how-runnertray-uses-the-github-api)
- [Troubleshooting](#troubleshooting)
- [Uninstall](#uninstall)
- [Data locations](#data-locations)
- [Command-line options](#command-line-options)

## Install and updates

The installer (`RunnerTray-win-Setup.exe`, or `RunnerTray-win-arm64-Setup.exe` on an ARM64 PC)
installs RunnerTray for your Windows user only. It needs no administrator rights. It adds RunnerTray
to the Start menu and starts it.

Windows can hide new tray icons behind the `^` arrow. To keep the icon in view, drag it onto the
taskbar.

The portable zip (`RunnerTray-win-Portable.zip` or `RunnerTray-win-arm64-Portable.zip`) needs no
installation. Extract it to a folder and run `RunnerTray.exe`.

**Updates.** The installed copy and the portable copy update themselves from GitHub Releases. After
an update, a notification links to what is new. To stop automatic updates, turn off **Install
updates automatically** in **Settings > General**. The tray menu still offers a new version.

**Beta channel.** To get new versions early, set **Get updates from** to **Beta** in **Settings >
General**. RunnerTray then also installs pre-releases. If you go back to **Stable**, a downloaded
beta is not installed.

**Windows SmartScreen.** RunnerTray is not code-signed yet. The first time, Windows can show
"Windows protected your PC". Select **More info**, then **Run anyway**. To check a download, compare
it with `SHA256SUMS.txt` in the release, or with the build log of the
[Release workflow](https://github.com/azharudh33n/runner-tray/actions/workflows/release.yml).

## First start and sign-in

### Welcome window

The first time RunnerTray starts for your Windows user (after a new install, or the first start of a portable copy), a welcome window opens. Updates, and Setup.exe over a copy that has settings, do not show it again:

1. **Sign in.** Select **Sign in with GitHub…**. If the GitHub CLI is signed in, you can select
   **Use the GitHub CLI sign-in** instead.
2. **Choose what to watch.** **Watch** lists your account and your organizations, and says where
   RunnerTray is installed. You can also type repository names. Empty means every repository with
   recent pushes.
3. **Start with Windows.** **Start RunnerTray when I sign in to Windows (recommended)** is selected
   after a new install. Clear it if you start RunnerTray yourself. You can change it before you sign in.

The welcome window is the setup step of the install: Setup.exe has no options page, so it starts
RunnerTray and RunnerTray opens this window.

Step 2 and **Done** are available after you sign in; until then, Enter selects **Sign in with GitHub…**.
Select **Done** to save and open the panel. Select **Skip** to keep the default settings. **Done**
and **Skip** both keep your Start with Windows choice: **Skip** never turns it off. You can change
everything later in **Settings**.

### Sign in with GitHub

<img src="sign-in.png" alt="Sign in with GitHub window with a one-time code" width="420">

1. In the panel, select **Sign in with GitHub**. You can also right-click the tray icon, then
   select **Sign in with GitHub…**.
2. Select **Copy code and open GitHub**.
3. Paste the code on the GitHub page, then select **Authorize**.
4. To see the repositories of an organization, select **Install** in the panel when RunnerTray asks.
   Then choose the organization. An organization owner may have to approve it.

RunnerTray uses the [RunnerTray GitHub App](https://github.com/apps/runnertray). The app can only
read. It never changes anything.

| Permission | Access | Used for |
|---|---|---|
| Actions | Read | Workflow runs |
| Metadata | Read | Repository names (GitHub requires it) |
| Self-hosted runners (organization) | Read | Runner status. Organization owners only. |
| Pull requests | Read | [My pull requests](#my-pull-requests): the head commit of your pull requests |
| Checks | Read | [My pull requests](#my-pull-requests): the checks of that commit |

Your sign-in is saved in Windows Credential Manager, encrypted for your Windows user. RunnerTray
renews it automatically for up to 6 months.

**Sign out.** Right-click the icon, then select **Sign out**. To remove the access completely, also
revoke it in [GitHub > Settings > Applications](https://github.com/settings/apps/authorizations).

### GitHub CLI and GITHUB_TOKEN

If you did not sign in, RunnerTray uses your `gh auth login` sign-in. It also uses a `GITHUB_TOKEN`
environment variable. To see the runners of an organization with the GitHub CLI sign-in, run
`gh auth refresh -h github.com -s admin:org`.

## Start with Windows

When Start with Windows is on, RunnerTray starts when you sign in to Windows, so you see your builds
after every restart.

- **New install.** Setup.exe turns Start with Windows on for a new Windows user. The welcome window
  shows it as **Start RunnerTray when I sign in to Windows (recommended)**. Clear the check box if
  you do not want it. The portable zip starts with it off; select it in the welcome window.
- **Update.** An update keeps your choice, also when it is off. If Start with Windows is off after
  an update, RunnerTray asks once with the notification **Start RunnerTray with Windows?** Select
  **Turn on** to turn it on, or **Not now** to keep it off. RunnerTray does not ask again. If
  Windows cannot show notifications with buttons, a message shows instead: select it to open
  **Settings > General**, where you can turn it on.
- **Task Manager.** If you turn RunnerTray off in the Startup tab of Task Manager (or in **Settings >
  Apps > Startup** of Windows), RunnerTray respects that. The tray menu says "off in Task Manager",
  and RunnerTray does not ask after an update. Select it in the tray menu or in **Settings >
  General** to turn it on again.
- **Your organization.** An IT policy can turn Start with Windows on or off for you. Then the check
  box in the welcome window and in **Settings** cannot be changed and says "Set by your
  organization.", and RunnerTray does not ask after an update. See the [admin guide](ADMIN.md).

To change it later, use **Start with Windows** in the tray menu or in **Settings > General**.

## Several accounts

RunnerTray watches up to 5 accounts at the same time. For example, a personal account on github.com
and a work account on GitHub Enterprise Server. Each account has a server, an owner, repositories and
its own filters (branches, only my runs, pinned repositories).

<img src="popup-accounts.png" alt="The RunnerTray panel with two accounts, each in its own section" width="400">

To add an account:

1. Right-click the icon, then select **Settings**.
2. On the **Accounts** tab, select **Add…**.
3. Type a **Name** (for example "Work"), the **Server** (`github.com` or the address of your server)
   and the **Owner**.
4. Select **OK**, then select **Save**.
5. The panel shows **Sign in** for the new account. Select it.

With more than one account, the panel has one section for each account, with its name, owner and
summary. The tray icon shows the worst state of all accounts. Its tooltip names each account.
Notifications start with the account name, for example "Work: billing-core failed". With one
account, the panel has no account sections.

Each account has its own sign-in in Windows Credential Manager. The first account keeps the sign-in
of RunnerTray 1.2 and older, so you stay signed in after an update.

- To sign out of one account, right-click the icon, then select **Accounts** and the account.
- To remove an account, select it in **Settings > Accounts**, then select **Remove**. This also removes
  its sign-in when you save.

The first github.com account also uses the GitHub CLI sign-in and `GITHUB_TOKEN`. Other github.com
accounts use only their own **Sign in with GitHub**, so they never show the data of the first
account. RunnerTray refreshes the accounts one after another, never at the same time. Each account
has its own rate limit.

## GitHub Enterprise Server

RunnerTray works with GitHub Enterprise Server 3.x. Add an account with the address of your server:
**Settings > Accounts > Add…**, or **Add a GitHub Enterprise Server account** in the welcome window.
RunnerTray uses the REST API at `https://SERVER/api/v3/`.

The RunnerTray GitHub App is on github.com only. To sign in to your server, choose one of these ways
in the **Sign in** window:

| Way | How |
|---|---|
| GitHub CLI | Run `gh auth login --hostname SERVER`. RunnerTray uses `gh auth token --hostname SERVER`. |
| Personal access token | Create a token on your server and paste it. RunnerTray saves it in Windows Credential Manager, never in the settings file. |
| An app from your administrator | An administrator registers a GitHub App or OAuth app on the server, with device flow turned on, and gives you its client ID. Type it in **Client ID** (**Settings > Accounts > Edit…**). Then **Sign in with GitHub** works as on github.com. |

A token needs read-only access:

| Token | Permissions |
|---|---|
| Fine-grained | Repository: **Actions: read** and **Metadata: read**. For My pull requests, also **Pull requests: read** and **Checks: read**. Organization: **Self-hosted runners: read**, only to see the runners of the organization. |
| Classic | `repo` (to read private repositories and their runs). `admin:org` only to see the runners of the organization. |

Links in the panel and in notifications open only pages on github.com and on the servers of your
accounts.

## Organizations and single sign-on

If the repositories of your organization do not show, the panel says why and offers the fix:

| Message | Cause | Fix |
|---|---|---|
| Your organization *X* uses single sign-on. Authorize RunnerTray for *X*. | The organization uses SAML single sign-on, and your sign-in is not authorized for it. | Select **Authorize**. GitHub opens the single sign-on page of *X*. Sign in there, then wait for the next refresh. |
| Install RunnerTray on *X* to see its repositories. | The RunnerTray GitHub App is not installed on *X*. | Select **Install** and choose *X*. An organization owner may have to approve it. |
| RunnerTray can see *N* of *M* repositories in *X*. Choose more. | The app is installed on selected repositories only. | Select **Choose repositories**. GitHub opens the installation settings of *X*. Add repositories, or select **All repositories**. |
| RunnerTray does not have the "*permission*" permission on *X*. An owner of *X* must approve it. | The app has a new permission that an owner of *X* did not approve yet. | Ask an owner of *X* to approve the new permission in the installation settings. |
| Your token cannot read *X*. Give it the "*permission*" permission, or sign in with GitHub. | A fine-grained token does not have the permission that GitHub names. | Select **How to fix** and add the permission to the token. Or use **Sign in with GitHub**. |
| The GITHUB_TOKEN cannot read *X*. Give it the "*permission*" permission, or sign in with GitHub. | The `GITHUB_TOKEN` environment variable does not have the permission. | Add the permission to that token, or use **Sign in with GitHub**. |
| Only organization owners can see self-hosted runners. | GitHub shows the runners of an organization to its owners only. | Nothing to fix. Runs still show. Ask an owner if you need the runner list. |

On GitHub Enterprise Server, the messages name the server. For example: "Your token cannot read *X*
on *SERVER*. Give it the "*permission*" permission or the repo scope."

**Diagnostics** (right-click the icon) has an **Access** line. It shows who is signed in, if
RunnerTray found an installation on the owner, and if single sign-on is necessary.

## The tray icon

The tray icon shows the state with a shape and a color:

![Tray icon states](tray-states.png)

| Shape | State |
|---|---|
| Check | All runs pass. |
| Play | Jobs run. |
| Cross | The latest run of a workflow failed. |
| Exclamation mark | Needs attention: sign in, the rate limit is reached, or GitHub has a problem. |
| Dash | Loading, or offline. |

Left-click the icon to open or close the panel. Right-click it for the menu.

**Tray menu:** Open, Refresh now, Sign in or Sign out, Accounts (with several accounts), Open in
GitHub, Settings, Diagnostics, Team screen, Notifications (pause or resume), "Start with Windows: on"
or "off", an update when one is ready, Uninstall RunnerTray (portable copy: Remove RunnerTray), Exit.

**Start with Windows.** The menu item says "on" or "off" and has a check mark when it is on. If you
turn RunnerTray off in the Startup tab of Task Manager, the menu says "off in Task Manager". Select
it to turn it on again. See [Start with Windows](#start-with-windows).

## The panel

<img src="popup.png" alt="The RunnerTray panel in the dark theme: summary, jobs on this PC, and recent runs" width="400">

The panel opens above the tray. From top to bottom it shows:

- **Summary:** how many runs are running, queued and failing, and how many runners are online.
- **Runner summary per label**, for example "linux-x64: 3 busy, 1 idle, 1 offline". See
  [Runner health](#runner-health).
- **This PC:** the runner containers on this PC. See
  [Runner containers on this PC](#runner-containers-on-this-pc).
- **Recent runs** across all your repositories, or the repositories you choose. Each run shows the
  repository, workflow, branch, trigger, author and age.
- **My pull requests**, when you turn it on. See [My pull requests](#my-pull-requests).
- **Self-hosted runners** of the organization: online, busy or offline, with their labels.

Running jobs show a live timer and the estimated time left. The estimate comes from the usual
duration of recent successful runs. A run that takes longer than usual says so.

Hover a run to see its commit message or pull request title. For a failing workflow, the tooltip and
the summary line say since which run it fails, for example "Failing since a run by jlee": the author
and commit of the first failing run after the last success. That run is where to look first; the cause
can also be a flaky test or a change outside the repository.

**Run details.** Click a run, or press Enter or Space, to see its jobs and the failed step, with
links to the logs and to the run on GitHub. RunnerTray reads the jobs when you open a run, and again
when that run changes.

**Search.** Press Ctrl+F, or select the magnifier, to show only the runs that match the text you
type. The search uses the repository, workflow, branch, author and commit text. Screen readers say
how many runs match.

### Actions

| Action | Result |
|---|---|
| Left-click the tray icon | Open or close the panel |
| Click a run | Show or hide its jobs |
| Click a pull request in My pull requests | Open the pull request |
| Click the My pull requests header | Show or hide the section. RunnerTray remembers it. |
| Click a busy runner on this PC | Open the Actions page of the repository |
| **Refresh** (circle arrow) | Refresh now |
| **⚙** | Open Settings |
| **Search** (magnifier) | Search the recent runs |
| Esc, or click outside the panel | Close the panel |

### Keyboard

| Key | Action |
|---|---|
| Ctrl+Alt+Shift+R | Open or close the panel from anywhere. Change it or turn it off in **Settings > General**. |
| Win+B, then the arrow keys | Move to the RunnerTray icon in the tray |
| Shift+F10 or the Menu key | Open the tray menu, then select **Open** |
| Tab, Shift+Tab, Up, Down | Move between runs |
| Enter or Space | Show or hide the jobs of the selected run. On a runner, open it on GitHub. On a pull request, open it. |
| Ctrl+Enter | Open the selected run on GitHub without its jobs. On a pull request, open its failing check. |
| Ctrl+F | Search the recent runs. Down moves to the first match. |
| F5 | Refresh now |
| Esc | Clear and close the search. With no search, close the panel. |

## Notifications and rules

<img src="notification.png" alt="Notification for a failed run" width="400">

RunnerTray shows a Windows notification when a run fails, is fixed, or fails again. Optionally, it
also notifies when a run passes or starts. A workflow is fixed when it passes after a failure on the
same branch. Several events in one refresh come as one notification.

Click a notification to open the run, or use its buttons:

- **Open run:** opens the run on GitHub.
- **Open logs:** opens the logs of the failed job.
- **Mute workflow:** adds the workflow to **Mute workflows**.

If RunnerTray is closed when you select a button, Windows starts RunnerTray, and RunnerTray then does
what you selected. If Windows cannot show these notifications, RunnerTray uses a simple notification
without buttons.

### Less noise

- **Choose the events.** In **Settings > Notifications**, choose which run results notify, and which
  run events: Push, Pull request, Schedule, Manual (`workflow_dispatch`) and Other.
- **Mute workflows, people and bots.** Muted runs still show in the panel.
- **Pause.** Right-click the icon, select **Notifications**, then **Pause for 1 hour** or **Pause
  until tomorrow**. Select **Resume** to end the pause.
- **Quiet times.** RunnerTray stays quiet while a full-screen app or a presentation runs. Windows Do
  Not Disturb also applies.
- **Sound.** Turn on **Play a sound** to play the Windows notification sound.

### Rules per workflow

A rule gives one workflow or repository its own notification level. For example, every result for
`web/Deploy` and failures only for `*/Nightly`.

1. In **Settings > Notifications**, select **Rules per workflow…**.
2. Add a pattern: `owner/repo/Workflow name`, `repo/Workflow name`, `*/Workflow name`, `owner/repo`
   or `repo`.
3. Choose the level:
   - **Use my settings:** the settings on the Notifications tab.
   - **Every result:** started, failed, failed again, fixed and passed.
   - **Failures only:** failed, failed again and fixed.
   - **Off:** no notifications.

The most specific pattern wins. For equal patterns, the first rule in the list wins. A muted
workflow wins over a rule of the same pattern type. Mute people, Mute bots, Run events, a pause and
Windows Do Not Disturb still apply. **Add muted workflows as rules** in the dialog moves the Mute
workflows list into rules. At most 100 rules.

## Runner health

RunnerTray tells you when runners have a problem, before anyone opens GitHub. The panel shows a
summary of the self-hosted runners per label, for example "linux-x64: 3 busy, 1 idle, 1 offline". It
also shows how many runs wait too long for a runner.

A notification comes when:

- A self-hosted runner that was online is offline for more than 5 minutes. A second notification
  comes when it is online again.
- A run waits for a runner for more than 10 minutes. RunnerTray then reads the jobs of the run once
  (one request) to name the labels it waits for. Runs that wait for an approval are not counted.
- A runner container on this PC stops before its job finished. One minute after the container
  stops, RunnerTray checks the job on GitHub (at most one request). A job that passed, failed at a
  step, or was cancelled gives no alert. So ephemeral runners that exit after each job stay quiet.

Each problem gives one notification, never at start-up. The pause and quiet rules of other
notifications apply. To change the limits or turn an alert off, use the **Runners** tab of
**Settings**.

## Runner containers on this PC

If you run GitHub Actions runners in Docker on the same PC (for example with
[myoung34/docker-github-actions-runner](https://github.com/myoung34/docker-github-actions-runner)):

1. Give the containers a Docker label, for example `ci-job=build-box`.
2. In **Settings > Runners**, type the label in **Docker label on this PC**.
3. If the runner work folder is not `/actions-runner/_work`, type it in **Runner work folder**.

The panel then shows **This PC**: which repository and job each container runs, with a live
timer. RunnerTray reads the runner log (`Running job: …`) and the checked-out folder every 5
seconds. Docker must be on your `PATH`.

## My pull requests

**My pull requests** is a section below Recent runs. It is off by default in RunnerTray 1.3.0. To
turn it on, select **Show my pull requests** in **Settings > Accounts**.

The section shows:

- Your open pull requests, with the state of their checks: failing, running or ready to merge. A
  failing pull request names the failing check.
- The pull requests that wait for your review.

Click a pull request, or press Enter, to open it. Ctrl+Enter opens its failing check. Click the
section header to show or hide the section.

With **Notify me about my pull requests** on, RunnerTray notifies you once per change: when the checks of your pull
request fail or turn green ("Ready to merge"), and when someone asks for your review.

**Permissions.** My pull requests needs the permissions "Pull requests: read" and "Checks: read". If
your sign-in or token does not have them, the panel says so once, for example "Pull requests need the
"Checks" permission". RunnerTray then stops reading pull requests until you change a setting. Runs
are not affected. To fix it:

- With a fine-grained token, add both permissions to the token.
- With the RunnerTray GitHub App on an organization, an owner of the organization must approve the
  new permissions.
- Or turn off **Show my pull requests**.

RunnerTray reads pull requests at most every 2 minutes. See
[How RunnerTray uses the GitHub API](#how-runnertray-uses-the-github-api).

## Team screen

The team screen is a large view of the builds for a monitor that the whole team can see. To open
it, right-click the icon, then select **Team screen**. It fills the display that you choose in
**Settings > General > Team screen monitor**.

- There is one tile for each watched workflow. The latest run on the default branch (`main`,
  `master` or `trunk`) comes first, then other branches if there is room.
- Each tile shows the status in words and as a shape, never color alone, with the repository,
  workflow and branch.
- A failed run says since which run it fails ("Failing since a run by jlee"). A running run shows the elapsed time and the
  estimated time left. A finished run shows its age.
- Failing tiles come first, then running, then passing. The header shows the counts and the runner
  health (busy, idle and offline).
- The text grows with the window. The light, dark and high contrast themes apply.

| Key | Action |
|---|---|
| F11 | Switch full screen on or off |
| Esc | Leave full screen |
| Alt+F4 | Close the team screen |
| Tab, arrow keys | Move between tiles |
| Enter | Open the run on GitHub |

While the team screen is full screen, the display does not go to sleep. The team screen uses the data
RunnerTray already has. It makes no extra GitHub requests.

**A PC for a team monitor.** Start RunnerTray with `RunnerTray.exe --team-screen`. If RunnerTray
already runs, this command opens its team screen. To open the team screen each time Windows starts:

1. Turn on **Start with Windows**.
2. Open `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run` in the Registry Editor.
3. In the `RunnerTray` value, add ` --team-screen` after the quoted path.

RunnerTray keeps the argument when it updates the entry.

## CCTray feed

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

- **CCTray** (CruiseControl.NET) on this PC: select **File > Settings > Build Projects > Add > Add
  Server**, select **Supply a custom HTTP URL**, type `http://127.0.0.1:8452/cctray.xml`, then choose
  the projects.
- **Nevergreen** on this PC: on the **Tracking** page, add the feed
  `http://127.0.0.1:8452/cctray.xml` and select the projects.
- **Scripts:** `curl http://127.0.0.1:8452/status.json`.
- **CCMenu** (macOS) and **BuildNotify** (Linux) read the same format. But the feed is on this PC
  only, so they cannot read it from another computer.

The feed is off by default. It listens on `127.0.0.1` only, so other PCs cannot connect. It needs no
administrator rights. It answers only `GET` requests for these two addresses, and only for the host
names `127.0.0.1` and `localhost`, so a web page cannot read it. Other addresses get "404 Not Found".
The feed uses the data RunnerTray already has and makes no GitHub requests.

**Shared PCs:** on a PC where several people are signed in at the same time, such as a remote desktop
(terminal) server, the other users of that PC can also read the feed. It has no sign-in. It shows the
names of your repositories and workflows, the run results and links to the runs. Do not turn the feed
on for a private account on such a PC.

If another app uses port 8452, choose another **Port**. RunnerTray tells you when it cannot use the
port. Demo mode never opens the feed.

## Settings reference

<img src="settings.png" alt="Settings window" width="420">

Right-click the icon, then select **Settings**. The settings are on four tabs: **Accounts**,
**Runners**, **Notifications** and **General**. Ctrl+Tab moves between the tabs. Changes apply when
you select **Save**.

RunnerTray saves the settings in `%APPDATA%\RunnerTray\config.json`. If you edit that file, RunnerTray
reloads it. If the file has an error, RunnerTray uses the default settings until you fix it.

If your organization sets a setting with a policy, Settings shows it turned off with "Set by your
organization". **Diagnostics** lists the policies. See the
[admin guide](ADMIN.md#policies-group-policy-and-intune).

### Accounts tab

| Setting | Default | Meaning |
|---|---|---|
| Accounts | One github.com account | Up to 5 accounts. Use **Add…**, **Edit…**, **Remove**, **Move up** and **Move down**. **Sign in…** signs in to the selected account when it is not signed in. See [Several accounts](#several-accounts). |
| Look back (days) | 2 | How far back to look for active repositories. |
| Runs shown | 15 | Number of runs in the panel, for each account. |
| Hide passing runs | Off | Leave passing runs out of the list. Runs that wait for an approval stay. The summary line still counts every run. |
| Show my pull requests | Off | Show [My pull requests](#my-pull-requests) below Recent runs. Needs the "Pull requests: read" and "Checks: read" permissions. |
| Notify me about my pull requests | Off | Notify when the checks of your pull request fail or turn green, and when someone asks for your review. Works only when Show my pull requests is on. |
| Refresh when idle | 60 s | While runs are active, RunnerTray refreshes every 15 s. After 30 quiet minutes, every 5 minutes. |

### Account settings (Add or Edit on the Accounts tab)

| Setting | Default | Meaning |
|---|---|---|
| Name | The owner | Shown in the panel section and in notifications, for example "Work". |
| Server | github.com | `github.com`, or the address of your GitHub Enterprise Server. |
| Owner | You | The GitHub user or organization to watch. |
| Repositories | All | Names to watch. At most 100, because each repository costs one request per refresh. Empty: every repository with a push in the last *Look back* days (at most 40). If config.json lists more than 100 (possible in RunnerTray 0.9.9), RunnerTray watches the first 100, and **Diagnostics** says how many it left out. |
| Branches | All | Only runs on these branches, comma-separated. `*` matches any text, for example `main, release/*`. Applies to the list, the tray icon and notifications. At most 50. |
| Only my runs | Off | Only runs that you started. Applies to the list, the tray icon and notifications. |
| Pinned repositories | None | Runs of these repositories come first in the list. Nothing is hidden. At most 50. |
| Client ID | None | GitHub Enterprise Server only: the client ID of an app that your administrator registered, for **Sign in with GitHub**. |

With **Only my runs**, or with one exact branch name, GitHub filters the runs, so the list stays full.
With other branch filters, older matching runs fill the list when the newest runs do not match. The
panel says when runs are filtered.

### Runners tab

| Setting | Default | Meaning |
|---|---|---|
| Show the organization's self-hosted runners | On | Show the runners of the organization. Organization owners only. |
| Runner name contains | All | Show only the runners whose name contains this text. |
| Docker label on this PC | None | The label of runner containers on this PC, for example `ci-job=build-box`. Turns on **This PC**. |
| Runner work folder | `/actions-runner/_work` | The work folder inside those containers. |
| Alert when a runner is offline for more than | On, 5 minutes | A self-hosted runner that was online is offline for longer than this. |
| Alert when a job waits for a runner more than | On, 10 minutes | A queued run waits for a runner for longer than this. |
| Alert when a runner container on this PC stops | On | A runner container stops before its job finished on GitHub. Needs the Docker label. |

### Notifications tab

| Setting | Default | Meaning |
|---|---|---|
| Notify when a run fails, passes, starts, is fixed, fails again | Fails, fixed, fails again | Which run results notify. |
| Run events | All | Which run events notify: Push, Pull request, Schedule, Manual (`workflow_dispatch`) and Other (every other event). |
| Play a sound | Off | Play the Windows notification sound with a notification. |
| Rules per workflow | None | See [Rules per workflow](#rules-per-workflow). |
| Mute workflows | None | No notifications for these. Comma-separated: `repo`, `owner/repo` or `repo/Workflow name`. Settings puts a name that has a comma in double quotes, for example `"web/Build, test"`. Case does not matter. **Mute workflow** on a notification adds to this list. At most 100. |
| Mute people | None | No notifications for runs started by these GitHub logins, comma-separated. Their runs still show in the panel. At most 50. |
| Mute bots | Off | No notifications for runs started by bot accounts: logins that end in `[bot]`, for example `dependabot[bot]`. |

### General tab

| Setting | Default | Meaning |
|---|---|---|
| Shortcut key | Ctrl+Alt+Shift+R | Opens or closes the panel from anywhere. If another app uses it, RunnerTray says so once. Choose another key or **Off**. After an update from a version without a shortcut key, RunnerTray does not warn about the default key; it only writes it to the log. |
| Language | System | **System** follows the Windows display language. Or choose English, Deutsch, Español, Français or 日本語. Applies after a restart. |
| Theme | System | **System** follows **Settings > Personalization > Colors > Choose your app mode** in Windows, and changes when Windows does. Or choose **Light** or **Dark**. High contrast mode always uses your system colors. |
| Group runs by | None | Headers in Recent runs: by **Repository** (in list order) or by **Status** (failed, running, queued, passed, cancelled). |
| Compact rows | Off | Smaller rows, one line for each run. |
| Start with Windows | On (new install), off (portable) | Start RunnerTray when you sign in to Windows. Updates, and Setup.exe over a copy that has settings, keep your choice, also when you turned it off in Task Manager. See [Start with Windows](#start-with-windows). |
| Install updates automatically | On | Installer and portable zip only. |
| Get updates from | Stable releases | The update channel. **Beta** also installs pre-releases. A change applies at the next update check. |
| Export settings, Import settings | | See [Share settings with your team](#share-settings-with-your-team). |
| Include Docker settings when exporting | Off | Put the Docker label and the work folder in an exported file. |
| Team screen monitor | Main display | The display that the [team screen](#team-screen) fills. |
| Share status as a CCTray feed on this PC | Off | See [CCTray feed](#cctray-feed). |
| Port | 8452 | The port of the CCTray feed, 1024 to 65535. Select the address under it to copy it. |

## Share settings with your team

To give your team the same watch list, filters and notification rules:

1. In **Settings > General**, select **Export settings…** and save the file.
2. Share the file, for example in your repository or team chat.
3. Each person selects **Import settings…** and chooses the file.
4. RunnerTray shows what changes and asks before it imports. The new settings apply at once.

The file contains the accounts (server, owner, repositories and filters), but never your sign-in or
tokens. When you import, an account on the same server as one of yours keeps your sign-in. Another
account asks you to sign in.

Personal settings stay on each PC: shortcut key, refresh interval, updates, a notification pause,
sound, theme, grouping, compact rows, language, team screen monitor and the CCTray feed. The Docker
label and work folder are in the file only if you select **Include Docker settings when exporting**.

Lists longer than the limits in the [settings reference](#settings-reference) are cut. The import
says so first, for example "500 repositories; only the first 100 are kept". RunnerTray ignores
settings that it does not know, so the file also works across versions.

## Languages

RunnerTray is available in English, German (Deutsch), Spanish (Español), French (Français) and
Japanese (日本語). This includes the panel, the tray menu, Settings, every dialog and the
notifications. RunnerTray follows the Windows display language. A Windows language without a
translation shows English.

To choose another language, use **Settings > General > Language**. The change applies when
RunnerTray starts again. Words that GitHub uses, such as workflow, runner and pull request, stay as
GitHub writes them.

<img src="popup-de.png" alt="The RunnerTray panel in German" width="400">

The translations are machine-made. If a text is wrong or sounds odd, please correct it. See
[Translating RunnerTray](TRANSLATION.md), which also explains how to add a language.

## Accessibility

RunnerTray follows [WCAG 2.2](https://www.w3.org/TR/WCAG22/) level AA where it applies to a desktop
app.

| WCAG | What RunnerTray does |
|---|---|
| 1.4.1 Use of color | Every status has a shape (check, cross, play, clock, dash, exclamation mark) and words, not only a color. |
| 1.4.3 Contrast (minimum) | All text has a contrast ratio of at least 4.5:1, in the dark and the light theme. A unit test checks every color pair. |
| 1.4.11 Non-text contrast | Status badges, their shapes, the search box border and the focus ring have at least 3:1 against the background. |
| 1.4.4 Resize text | Follows **Settings > Accessibility > Text size** in Windows (up to 225%) and display scaling. |
| 1.4.10 Reflow | The summary line wraps when the text does not fit. |
| Windows high contrast | In high contrast mode (contrast themes), RunnerTray uses your system colors, whatever the Theme setting. |
| 2.1.1 Keyboard | Everything works with the keyboard. See [Keyboard](#keyboard). |
| 2.4.3, 2.4.7 Focus order and focus visible | Focus moves from top to bottom and has a clear ring. |
| 4.1.2 Name, role, value | Each row tells screen readers its status, repository, workflow, branch and time, for example "Failed. atlas-mobile, Android release. release/3.2, push, jlee. 8 min ago". |
| 2.2.2 Pause, stop, hide | Nothing flashes or animates. Only the timers count up. |
| 4.1.3 Status messages | Problems and sign-in progress are announced to screen readers. |

Every build runs [Axe.Windows](https://github.com/microsoft/axe-windows) on the panel, Settings, Sign
in and Diagnostics windows (0 errors required). UI Automation tests read every row as a screen reader
does.

<img src="popup-light.png" alt="The RunnerTray panel in the light theme, with runs grouped by repository" width="400">

## How RunnerTray uses the GitHub API

RunnerTray follows the
[REST API best practices](https://docs.github.com/en/rest/using-the-rest-api/best-practices-for-using-the-rest-api)
of GitHub:

- It sends one request at a time, never in parallel.
- It uses conditional requests (ETags). When nothing changed, GitHub answers "304 Not Modified",
  which does not count against your rate limit. Most refreshes cost nothing.
- It obeys `retry-after`, `x-ratelimit-reset` and `x-poll-interval`, and it backs off on errors.
- It pauses while your screen is locked or the PC sleeps. It refreshes at once after unlock, after
  sleep, and when the network comes back.

**My pull requests** has its own timer:

- At most one read every 2 minutes, and at most 25 requests for each read: 2 searches, then the head
  commit and the checks of your pull requests.
- RunnerTray reads the checks of a commit again only when the head commit changed, while checks run,
  or after 10 minutes.
- The searches have their own GitHub limit (30 a minute). When it is reached, only the searches wait.
  Runs still refresh.
- RunnerTray skips a pull request that GitHub refuses (for example because of an IP allow list)
  until the pull request changes.

**Diagnostics** (right-click the icon) shows the rate limit left, the search limit, the number of
requests and cache hits, and recent errors. **Copy** puts the report on the clipboard for a bug
report. The report contains no tokens.

## Troubleshooting

When something is wrong, a message at the top of the panel says what, and offers the fix.

| Message | Cause | Fix |
|---|---|---|
| Sign in to GitHub to see your runs. | You are not signed in. | Select **Sign in with GitHub**. |
| Install RunnerTray on *X* to see its repositories. | The RunnerTray GitHub App is not installed on the owner. | Select **Install**. See [Organizations and single sign-on](#organizations-and-single-sign-on). |
| Single sign-on, some repositories, or a missing permission | See [Organizations and single sign-on](#organizations-and-single-sign-on). | Select **Authorize**, **Choose repositories** or **How to fix**. |
| Offline. Showing data from *HH:mm*. | GitHub cannot be reached. | Nothing, or select **Try again**. RunnerTray shows the last data with its time. It tries again with longer pauses, and at once when the network returns. |
| Offline. No data yet. | GitHub cannot be reached, and RunnerTray has no saved data. | Check your internet connection or proxy, then select **Try again**. See the [admin guide](ADMIN.md#network-proxy-and-firewall). |
| GitHub rate limit reached. RunnerTray waits until *HH:mm*. | Too many requests on this account. | Nothing. RunnerTray waits until GitHub allows requests again. **Diagnostics** shows the rate limit. |
| GitHub is having problems. RunnerTray keeps trying. | GitHub answers with a server error. | Nothing. Select **GitHub status** to see the GitHub status page. |
| The settings file has an error on line *N*. Default settings are used until it is fixed. | `config.json` is not valid JSON, or has a value RunnerTray cannot use. | Select **Open settings** and save your settings again. Or fix `%APPDATA%\RunnerTray\config.json` in a text editor. RunnerTray reloads it. |
| Pull requests need the "*permission*" permission. | Your sign-in or token does not have "Pull requests: read" or "Checks: read". | See [My pull requests](#my-pull-requests). Runs are not affected. |
| Something went wrong. | An unexpected error. | Select **Details** to open Diagnostics. The details are also in the log. |

Other messages:

| Message | Fix |
|---|---|
| *Key* is already used by another app. Choose another shortcut in Settings. | Choose another **Shortcut key** in **Settings > General**, or **Off**. |
| CCTray feed not available | Another app uses the port. Choose another **Port** in **Settings > General**. |
| Start with Windows: off in Task Manager | Select it in the tray menu to turn it on again. |
| Windows protected your PC | RunnerTray is not code-signed yet. Select **More info**, then **Run anyway**. |

**No tray icon.** Windows can hide new tray icons behind the `^` arrow. Drag the icon onto the
taskbar.

**Report a bug.** Right-click the icon, select **Diagnostics**, then **Copy**. Paste the report in a
[new issue](https://github.com/azharudh33n/runner-tray/issues/new/choose). The log files are in
`%LOCALAPPDATA%\RunnerTray-data\logs`.

## Uninstall

**Installed copy.** Do one of these:

- Right-click the tray icon, then select **Uninstall RunnerTray…**. Clear **Keep my settings** to
  also remove your settings.
- In Windows, open **Settings > Apps > Installed apps**, then uninstall RunnerTray. This keeps your
  settings for a reinstall.

Both remove the app, your saved sign-ins, the Start with Windows entry, the cache, the last data and
the logs.

**Portable copy.** Right-click the tray icon, select **Remove RunnerTray…**, then delete the folder.

To remove the access on GitHub too, revoke it in
[GitHub > Settings > Applications](https://github.com/settings/apps/authorizations).

## Data locations

| What | Where |
|---|---|
| Program (installed copy) | `%LOCALAPPDATA%\RunnerTray` |
| Settings | `%APPDATA%\RunnerTray\config.json` |
| Cache, last data, logs | `%LOCALAPPDATA%\RunnerTray-data` (logs in `logs`, kept for 7 days) |
| Sign-ins and tokens | Windows Credential Manager, one entry for each account. Each token is used only on the server it was made for. |
| Start with Windows | `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`, value `RunnerTray` |
| Default settings from IT | `%ProgramData%\RunnerTray\preset.json`. See the [admin guide](ADMIN.md). |

Logs never contain tokens. RunnerTray sends no telemetry. See [PRIVACY.md](../PRIVACY.md).

## Command-line options

| Command | Purpose |
|---|---|
| `RunnerTray.exe --demo` | Made-up data. No GitHub account needed. |
| `RunnerTray.exe --demo --lang de` | Demo in one language for this start: `en`, `de`, `es`, `fr` or `ja`. |
| `RunnerTray.exe --team-screen` | Open the [team screen](#team-screen) at start, or in a RunnerTray that already runs. |

For developer options (`--selftest`, `--screenshot`), see [CONTRIBUTING.md](../CONTRIBUTING.md).
