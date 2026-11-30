# Changelog

## 1.3.1

- **Start with Windows in the welcome window.** After a new install, the welcome window shows **Start RunnerTray when I sign in to Windows (recommended)** as its own check box, selected, with a note that you can change it later. It works before you sign in. **Done** and **Skip** both keep your choice; **Skip** never turns it off.
- **One question after an update.** If you updated with Start with Windows off (for example from 0.9.9), RunnerTray asks once with the notification **Start RunnerTray with Windows?** Select **Turn on** or **Not now**. It does not ask when you turned RunnerTray off in Task Manager, or when your organization sets Start with Windows.
- Without notification buttons, a message opens **Settings > General**, where you can turn Start with Windows on.
- The tests of RunnerTray no longer write to your RunnerTray log or your Credential Manager when you run them on your PC.

## 1.3.0

The biggest RunnerTray update since 0.9.9, which updates to it automatically and keeps your settings and sign-in. Windows 10 version 1809 or later, or Windows 11, on x64 or ARM64.

### Highlights

- **Runner health:** alerts when a self-hosted runner goes offline, when a job waits too long for a runner, and when a runner container on this PC stops before its job finished. A busy, idle and offline summary per runner label.
- **Notifications you can act on:** Windows notifications with **Open run**, **Open logs** and **Mute workflow**. Notifications when a workflow is fixed or still failing. Rules per workflow, mute people and bots, choose run events, and pause for 1 hour or until tomorrow.
- **Run details:** estimated time left, "failing since a run by …", jobs and the failed step when you open a run, and Ctrl+Enter to open it on GitHub.
- **Several accounts and GitHub Enterprise Server:** up to 5 accounts, each with its own sign-in and section in the panel.
- **My pull requests** (off by default; it needs two read permissions): checks of your pull requests and reviews that wait for you.
- **A panel that fits your Windows:** light and dark themes that follow Windows, search (Ctrl+F), grouping, compact rows, filters for branches and your own runs, pinned repositories.
- **Teams and IT:** a team screen for a shared monitor, a local CCTray feed for other build monitors, settings export and import, a preset file and Group Policy templates, and an [admin guide](docs/ADMIN.md).
- **Easy start:** a welcome window, clear fixes for organization single sign-on and app access, and **Start with Windows** that says "on" or "off" in words.
- **Languages:** English, German, Spanish, French and Japanese.
- **Updates:** stable and beta channels, a note about what is new after each update, and an ARM64 build.

Read the [user guide](docs/USER-GUIDE.md) for details. The full list of changes is below, in this section and in 1.3.0-beta.2.

### Changes since 1.3.0-beta.2

- **Updating from 0.9.9 keeps your choices.** If you turned off both failure and success notifications in 0.9.9, the new notifications (workflow fixed, still failing, runner alerts and pull requests) stay off too.
- **Setup.exe over an existing copy** keeps Start with Windows as you set it, also "turned off in Task Manager", and does not show the welcome window again. Only a new install for a new user turns Start with Windows on.
- After the update from 0.9.9, the "updated" notification also shows when you never signed in.
- If the shortcut key Ctrl+Alt+Shift+R is already taken, RunnerTray no longer warns people who updated from 0.9.9 and never chose a shortcut key. It writes the problem to the log only.
- Settings from 0.9.9 with more than 100 repositories: RunnerTray watches the first 100, writes a warning to the log, and **Diagnostics** says how many it left out.
- **My pull requests is off by default**, because it needs the "Pull requests: read" and "Checks: read" permissions. Turn it on in **Settings > Accounts**. Copies that already have the setting keep it.
- Update checks on the stable channel read the newest release directly from github.com, so they no longer count against the GitHub API limit of 60 requests an hour for each IP address (many PCs behind one company address shared it). The beta channel still uses the GitHub API.
- Saving Settings when the settings file has an error no longer loses what was in it: RunnerTray first keeps the file as `config.json.broken-DATE-TIME` next to it, and says so.
- The welcome window shows the owner and repositories that are already set (for example after a reinstall that kept the settings, or from your IT department's preset) and changes only what you change.
- RunnerTray starts when it cannot create its settings file (for example a read-only `%APPDATA%`): it uses the default settings and says so.
- The tray icon no longer uses more Windows resources each time the theme or the display changes.
- The check of runner containers on this PC no longer starts again while Docker is still answering, and an old answer never replaces a newer one.
- A proxy that asks for sign-in works: RunnerTray signs in to it as the Windows user (Kerberos or NTLM), also for updates.
- A portable or development copy no longer takes over Start with Windows from the installed copy. An entry for a copy that was moved or deleted, or for an old version of this install, is still repaired.
- The response cache removes files not used for 14 days and keeps at most 2000 files.
- "Update ready" shows once for each new version, not every 6 hours.
- RunnerTray runs `gh` and `docker` only from the folders in PATH, never from its own folder or the current folder.
- No ghost tray icon is left behind when RunnerTray restarts to install an update.
- Settings, Diagnostics, the welcome window and sign-in open once: a second request brings the open window to the front.
- When the GitHub CLI has no token, RunnerTray asks it again after 60 seconds, not before every request.
- A failed run that leaves the newest runs and comes back no longer notifies "still failing" again.
- The user guide and the admin guide say that other users of a shared PC (for example a remote desktop server) can read the CCTray feed.
- The panel no longer blames a person: a failing workflow says "Failing since a run by jlee" (the first failing run after the last success), in every language.
- The panel says "No runs yet" only when RunnerTray read the runs. Before the first refresh each account says "Loading…" (with its own badge shape), not signed in says "Runs show here after you sign in.", and after a failed refresh only the banner explains.
- Screen readers no longer read the focused row again on every refresh: the row keeps the focus, and Narrator speaks only when its status or text changed.
- Every row in the panel takes the keyboard focus, also notes, idle runners, empty states and runners of a personal account; the summary does too, and the panel's description has the summary for screen readers.
- With several accounts, the runners on this PC come after the account sections, so each account's summary stays at the top of its section. With one account nothing changes.
- A thin bar at the right edge of the panel shows that the list scrolls.
- Access keys (Alt+letter) are unique in every window and tab in English, German, Spanish, French and Japanese, for example the tray menu's **Accounts** and **Uninstall**. German, Spanish and French underline a letter of a word instead of "(&X)".
- Settings shows the help of each field as a tooltip too, not only to screen readers. **Notify me about my pull requests** is on its own line under **Show my pull requests**. The **Watch** tab is now **Accounts**, with a **Sign in…** button for an account that is not signed in. Number fields are narrower.
- The welcome window turns on step 2 and **Done** after you sign in; until then Enter selects **Sign in with GitHub…**, and **Skip** still works.
- Clearer words: "THIS PC", **Open on GitHub**, "5 min ago" and "2 h ago", "Choose your account or your organization", "Turn on … first" notes, "Checks not loaded yet", and notifications such as "CI on main, by jlee". German says "fehlgeschlagen" and "behoben" everywhere; French says "Tout est réussi" and "réussis : 2".

## 1.3.0-beta.2 (beta)

First beta of 1.3. It includes everything planned for 1.1, 1.2 and 1.3 (see docs/REVAMP.md). Only copies on the beta update channel install it; 0.9.9 users are not updated automatically.

- **Languages:** RunnerTray speaks English, German, Spanish, French and Japanese, and follows the Windows display language. Choose another one in **Settings > General > Language** (applies after a restart). The translations are machine-made: corrections are welcome, see [Translating RunnerTray](docs/TRANSLATION.md).
- **Several accounts:** watch up to 5 accounts at the same time, for example personal and work. Add them in **Settings > Watch** (Add, Edit, Remove, Move up and down); each has its own owner, repositories and filters, its own sign-in, and its own section in the panel. The tray icon shows the worst state of all accounts, and notifications start with the account name. With one account, nothing changes, and you stay signed in after the update.
- **GitHub Enterprise Server:** add an account with your server's address. Sign in with the GitHub CLI (`gh auth login --hostname SERVER`), a read-only personal access token (saved in Windows Credential Manager), or an app your administrator registered (its client ID). Links open only pages on github.com and on your accounts' servers.
- **Team screen:** a big view of the builds for a team monitor (tray menu, **Team screen**, or `RunnerTray.exe --team-screen`). One tile per workflow, failing first, with the status in words and a shape, who broke it, the elapsed time or age, and the runner health in the header. F11 switches full screen; choose the display in Settings > General.
- **CCTray feed:** select **Share status as a CCTray feed on this PC** in Settings > General, and build monitors such as CCTray or Nevergreen read `http://127.0.0.1:8452/cctray.xml` (and scripts read `status.json`). Off by default, on this PC only, and no extra GitHub requests.
- **Rules per workflow:** in **Settings > Notifications > Rules per workflow…**, choose **Every result**, **Failures only**, **Off** or your normal settings for one workflow or repository, for example every result for `web/Deploy` and failures only for `*/Nightly`. The most specific pattern wins. Your muted workflows keep working, and the dialog can turn them into rules. Rules are in exported settings.
- **For IT administrators:** a new [admin guide](docs/ADMIN.md) covers a silent install, Intune and Configuration Manager, and where RunnerTray keeps its data. `%ProgramData%\RunnerTray\preset.json` gives new users default settings, and Group Policy templates (`packaging/policy`) set the owner, repositories, updates, Start with Windows, shortcut key, allowed servers and the CCTray feed. Settings shows a value set by a policy as "Set by your organization", and Diagnostics lists the policies.
- **Notifications with buttons:** run notifications are Windows toasts with **Open run**, **Open logs** (the failed job's logs) and **Mute workflow**. Optional sound (Settings, **Play a sound**). If Windows cannot show toasts, RunnerTray uses the old notification.
- **Less noise:** mute people and bots (such as dependabot) in Settings, and choose which run events notify: push, pull request, schedule, manual or other. Muted runs still show in the panel. A workflow name with a comma stays one entry in **Mute workflows** (Settings shows it in quotes).
- **Welcome window** on the first start: sign in (or use the GitHub CLI sign-in), choose your account or one of your organizations, and see Start with Windows "on" or "off". When your organization's repositories do not show, the panel says why and opens the fix: authorize single sign-on, choose more repositories for the app, or add the missing token permission. Diagnostics shows the access state.
- **Export settings** and **Import settings** in Settings > General share the watch list, filters and notification rules with your team as a file. Import shows what changes first. The file never contains your sign-in. Long lists are cut (at most 100 repositories), and a settings file with a broken value no longer stops RunnerTray.
- **Runner health:** RunnerTray tells you when a self-hosted runner is offline for more than 5 minutes (and when it is back), when a run waits for a runner for more than 10 minutes, and when a runner container on this PC stops before its job finished (ephemeral runners that exit after each job stay quiet). Change or turn off each alert on the Runners tab of Settings.
- The panel shows a runner summary per label, for example "linux-x64: 3 busy, 1 idle, 1 offline", with a status shape and words.
- **Light theme:** the panel follows the Windows app mode (light or dark) and changes when Windows does. Choose Light or Dark in **Settings > General > Appearance**. Both themes meet WCAG 2.2 AA contrast; high contrast mode still uses your system colours.
- **Search and grouping:** press Ctrl+F (or the search button) to filter the recent runs as you type. Group runs by repository or by status, and choose **Compact rows** for one line per run. Long owner and repository names end with "…" and show in full in the tooltip.
- **Start with Windows** says its state in words: the tray menu shows "Start with Windows: on" with a check mark, or "Start with Windows: off". The menu stays open after you select it, a notification confirms the change, and screen readers say "checked" or "not checked". (Before, on and off looked the same.)
- A **Settings** button (⚙) in the panel header. In Settings, runner fields that do not apply are turned off, and notification options are in the order a run goes through them.
- **Better notifications:** RunnerTray tells you when a workflow is fixed or is still failing, and optionally when a run starts. Several events in one refresh come as one notification; click it to open the latest run.
- **Mute** repositories or workflows in Settings, and **pause** notifications for 1 hour or until tomorrow from the tray menu. RunnerTray stays quiet while a full-screen app or presentation runs; Windows Do Not Disturb also applies.
- **Hide passing runs** setting: the Recent runs list leaves out runs that passed and keeps every other run, including ones waiting for approval. The summary still counts every run. (#11)
- **Shortcut key** to open or close the panel from anywhere, Ctrl+Alt+Shift+R by default (Windows 11 uses Win+Shift+R for screen recording). Change it or turn it off in Settings. If another app already uses it, RunnerTray says so once and keeps running. (#12)
- **Start with Windows** is on after a new install (portable: off, as before). Updates keep your choice.
- Start with Windows shows the truth when you turn RunnerTray off in Task Manager's Startup tab: the menu says "turned off in Task Manager", and selecting it turns it back on. Uninstalling also removes the Task Manager mark. If the setting cannot be saved, RunnerTray tells you.
- Demo mode no longer changes the real Start with Windows setting.
- Each run's **commit message or pull request title** appears in its tooltip and is read by screen readers. No extra GitHub requests. (#13)
- **Branches** and **Only my runs** settings: watch only the runs that matter to you. The list, the tray icon and notifications follow them, and the panel says when runs are filtered. Older matching runs fill the list when the newest runs do not match. When you choose Only my runs or one exact branch, GitHub filters the runs, with no extra requests.
- **Pinned repositories** setting: runs of these repositories come first in the list.
- Running runs show the **estimated time left**, from the usual duration of recent successful runs. A run that takes longer than usual says so.
- **Who broke it:** for a failing workflow, the tooltip and the summary line name the author and commit of the first failing run after the last success.
- **Run details:** click a run, or press Enter or Space, to see its jobs and the failed step, with links to the logs. RunnerTray reads the jobs when you open a run and again when that run changes. Ctrl+Enter opens a run on GitHub without showing its jobs.
- **Beta update channel:** set **Get updates from** to Beta in Settings to also get pre-releases. If you go back to Stable, a downloaded beta is not installed. After an update, a notification links to what is new.
- **Settings** has four tabs (Watch, Runners, Notifications, General), so the window fits on small screens. Ctrl+Tab moves between them.
- **ARM64 build:** `RunnerTray-win-arm64-Setup.exe` and a portable zip run natively on ARM64 PCs and update from their own channel.
- **My pull requests:** a section below Recent runs shows your open pull requests with their checks (failing, running or ready to merge, with the failing check's name) and the pull requests that wait for your review. Enter opens a pull request, Ctrl+Enter its failing check. RunnerTray notifies you when your checks fail or turn green and when someone asks for your review. Turn both off in **Settings > Watch**.
- My pull requests needs the "Pull requests: read" and "Checks: read" permissions. Without them, the panel says so once and RunnerTray stops reading pull requests; runs are not affected.

## 0.9.9 (beta)

First stable release.

**Sign in**
- **Sign in with GitHub** button: copy a code, approve on github.com, done. No terminal, no token to create.
- Uses the RunnerTray GitHub App with read-only permissions (Actions, Metadata, Self-hosted runners).
- Tokens are kept in Windows Credential Manager and refreshed silently for up to 6 months.
- The GitHub CLI login and `GITHUB_TOKEN` still work.

**Reliable and light on the GitHub API**
- One request at a time, as GitHub recommends (0.1.0 sent them in parallel).
- Conditional requests with ETags: unchanged data costs no rate limit.
- Waits for GitHub's rate limits and backs off on errors instead of retrying at once.
- Refreshes every 15 seconds while runs are active, less often when quiet, and pauses while the screen is locked.
- Refreshes at once after unlock, wake from sleep, and when the network comes back.
- Shows the last good data, marked with its time, when GitHub cannot be reached.
- Clear messages with an action for every problem: sign in, install, offline, rate limit, GitHub outage, broken settings.
- Errors never close the app; details go to a log (`%LOCALAPPDATA%\RunnerTray-data\logs`).

**New windows**
- Settings window (no more editing JSON by hand; the file still works and reloads automatically).
- Diagnostics window: token source, rate limit, requests, cache hits, recent errors, copy for bug reports.

**Install and updates**
- `RunnerTray-win-Setup.exe` installs per user (no administrator rights) and updates itself from GitHub Releases.
- `RunnerTray-win-Portable.zip` for use without installing; it updates itself too.
- Uninstalling removes the saved sign-in, the Start with Windows entry, and the cache.

**Accessibility**
- Checked with Axe.Windows (0 errors) and Windows UI Automation tests on every build.
- Screen readers announce banners and sign-in progress.

## 0.1.0

First preview.
