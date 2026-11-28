# RunnerTray revamp plan (1.2 and 1.3)

Last updated: 28 November 2026. Status: proposal for the owner to approve.

This plan uses two research passes from 28 November 2026: a feature comparison of 12 similar
products, and a search for user demand in their issue trackers and in GitHub Community
discussions. Release 1.1 is on branch `release/1.1` and is not part of this plan.

## 1. Where RunnerTray stands

RunnerTray is the only tool found that shows GitHub Actions runs, organization self-hosted
runners and local Docker runner containers in one place. It is also one of very few Windows tray
apps for GitHub Actions. Most similar apps are small macOS menu bar apps.

| Product | Platform | What it does better than RunnerTray |
|---|---|---|
| Gitify (5.4k stars, MIT) | Windows, macOS, Linux | Several accounts, GHES, sounds, themes, grouping, translations |
| CCMenu 2 (Apache-2.0) | macOS | Reads any CCTray feed (Jenkins, GoCD and others) |
| BuildNotify (MIT) | Windows, macOS, Linux | CCTray feeds, a script on each notification, mute per project |
| Nevergreen (EPL-2.0) | Web | Wallboard for a team screen, many CI servers |
| GitactionBoard (Apache-2.0) | Web (Docker) | Team wallboard, produces a CCTray feed, Teams alerts |
| Summit Actions Monitor (BUSL) | Windows, Linux | Pull request view, settings per workflow, custom sounds |
| gh CLI / gh-dash (MIT) | Terminal | Re-run, cancel, logs, GHES, several accounts |
| CatLight (commercial) | Windows, macOS, Linux | Many CI systems, "I am investigating" for teams, PR reminders |

RunnerTray leads on: runners and Docker containers in the same app, read-only GitHub App
sign-in, tested accessibility, "who broke it", estimated time left, ETag-based polling.

## 2. What users ask for

Ranked by the strength of the evidence. "Covered" is checked against the code on `release/1.1`.

| # | Demand | Evidence | Covered |
|---|---|---|---|
| 1 | Private and organization repositories show up without trouble (SSO, app installation) | Top issues of RepoBar (28, 13, 10 reactions) and CCMenu2 #9 | Partly: "install" banner, no SSO guidance |
| 2 | Failure alerts for the default branch, whoever started the run | Community #43415 (100 upvotes) | Yes |
| 3 | Mute bots and chosen people (dependabot, renovate) | Community #5793 (363), CCMenu2 #11 | No |
| 4 | Jobs stuck on "Waiting for a runner" | actions/runner #3609 (92), #3872 (33) | No alert |
| 5 | Alert when a self-hosted runner goes offline | Many home-made scripts; 3 new apps in 2026 | No alert |
| 6 | Re-run or open logs straight from a notification | runner #432 (1450, shipped on web), VS Code ext. #214 | Partly: log link in the panel |
| 7 | GitHub Enterprise Server | VS Code ext. #12 (87, its top issue), Gitify #327 (19) | No |
| 8 | Several accounts (personal and work) | cli/cli #326 (508) | No |
| 9 | A "fixed" alert when a build is green again | CCMenu tradition, Slack workarounds | Yes (1.1) |
| 10 | Share or import the list of watched repositories | CCMenu2 #14 (its top issue), Gitify, Nevergreen | No |
| 11 | Pull request checks ("my PRs") | 4 competitors have a PR view | No |
| 12 | Team wallboard and CCTray feed for other tools | Nevergreen, GitactionBoard, CCMenu2 idea | No |
| 13 | Light theme, sounds, grouping | Gitify, Summit, BuildNotify | No (dark panel only) |

## 3. What not to build (traps)

- **History and analytics** (queue time charts, cost, use). GitHub has Actions metrics since
  March 2025, and Grafana exporters exist. The tray shows the state now, not history.
- **Workflow editing** and forms for manually triggered workflows. That belongs to the editor and
  to GitHub.
- **Approving deployments or controlling the runner autoscaler from the tray.** Risky, needs admin
  rights, and GitHub Mobile, Slack and Teams already do approvals.
- **A macOS version.** That market is crowded with small apps that got little attention. Stay the
  best Windows tool.
- **Other CI systems as native integrations.** That is CatLight's market. A CCTray feed (1.3) is
  the cheap way to work with other tools.

## 4. Revamp: two releases

Principle: **"Know before your team asks."** RunnerTray tells you about broken builds and broken
runners before anyone opens GitHub, and lets you act in one click.

### 1.2 "Runner health and one-click actions" (about 6 weeks)

Status 28 November 2026: A, B, C (except settings per workflow), D, E and F are built on branch
`release/1.2`, reviewed, and tested. Not yet released.

| Workstream | What ships | Demand # |
|---|---|---|
| A. Runner health | Alerts: runner offline for more than N minutes; a job queued for more than N minutes (per label); a local runner container exits. A "Runners" summary per label: busy, idle, offline, queued. | 4, 5 |
| B. Actionable notifications | Windows toasts with buttons: Open run, Open logs, Mute workflow. "Re-run" opens GitHub's re-run page, so sign-in stays read-only. Optional sound. Research is done: `docs/notifications-toasts.md`. | 6, 13 |
| C. Noise control | Mute by actor, with a "Mute bots" switch (`[bot]` accounts). Filter by event (push, pull request, schedule). Settings per workflow: notify, mute, or default. | 3 |
| D. Panel revamp | Light theme that follows Windows. Group runs by repository or by status. Search box (Ctrl+F). Fit long owner names. Compact density option. | 13 |
| E. First run and sign-in | A short welcome window instead of balloons: sign in, choose owner and repositories, Start with Windows (shown on). Clear messages for SAML SSO ("authorize RunnerTray for org X"), for a missing app installation, and for fine-grained tokens. | 1 |
| F. Share settings | Export and import watched repositories and filters as a file, for a team. | 10 |

### 1.3 "Teams and enterprise" (about 6 weeks)

| Workstream | What ships | Demand # |
|---|---|---|
| G. GHES | A server address per account; device flow against GHES; tested on GHES 3.x. | 7 |
| H. Several accounts | Personal and work accounts at the same time, one section each in the panel. | 8 |
| I. Pull requests | "My pull requests": checks state, failing check, review requested. | 11 |
| J. Team screen and feed | A large window for a team monitor. A local CCTray XML feed (localhost only, off by default) for CCMenu, Nevergreen and BuildNotify. | 12 |

Decision in this plan: **GHES before several accounts.** GHES has the strongest evidence in
similar tools (the top open issue of GitHub's own VS Code extension). Both share one change: an
account model with its own server address. Build that once, in G.

## 5. Team for 1.2

The same model as 1.1: one engineer per workstream, each in their own Orca worktree, with file
ownership and an integration lead who merges, tests and reviews.

| Role | Workstreams | Main files |
|---|---|---|
| Runner health engineer | A | GitHubSource (runners), new RunnerHealth in Core, NotificationPolicy hook |
| Notifications engineer | B, C | NotificationPolicy, new toast layer, RunFilter, Settings Notifications tab |
| UI engineer | D | PopupForm, RowControl, Theme |
| Onboarding engineer | E, F | new WelcomeForm, SignInForm, GitHubSource errors, AppConfig import/export |
| Integration lead (CTO) | merges, review, release | release/1.2 branch, CI, screenshots |

Order of work: A and D can start at once. B depends on one decision: whether toasts mean
changing the target framework to `net8.0-windows10.0.17763` (about 25 MB more). E can start at
once. C starts after B has the toast layer.

## 6. How we know it worked

RunnerTray has no telemetry and will not add it. Measure from public signals:

- Downloads per release (GitHub Releases, winget after submission).
- GitHub stars and issues: fewer "my org repos do not show" reports after E.
- Time to first useful view on a clean PC: under 2 minutes from Setup.exe to seeing runs
  (checked by hand each release).
- Accessibility: 0 Axe errors on every window; manual Narrator pass before each release.

## 7. Decisions for the owner

1. Approve the scope and order: 1.2 runner health and actions, then 1.3 GHES and accounts.
2. Keep sign-in read-only (Re-run opens GitHub), or add an optional "allow re-run" permission?
   Recommendation: keep it read-only in 1.2.
3. Approve the target framework change for toasts (about 25 MB larger download).
4. Ship 1.1 first: push `release/1.1`, open a pull request, tag `v1.1.0-beta.1`.
