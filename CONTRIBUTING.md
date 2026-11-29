# Contributing to RunnerTray

Thank you for helping. Bug reports, ideas, documentation fixes and code are all welcome.

## Before you start

- **Bugs:** open an [issue](https://github.com/azharudh33n/runner-tray/issues/new/choose) with the
  bug template. Attach the report from **right-click the tray icon → Diagnostics → Copy**. It
  contains no tokens.
- **Ideas:** check the [roadmap](docs/ROADMAP.md) first, then post in
  [Discussions → Ideas](https://github.com/azharudh33n/runner-tray/discussions/categories/ideas).
  Ideas that people support become feature issues.
- **Questions:** ask in [Discussions → Q&A](https://github.com/azharudh33n/runner-tray/discussions/categories/q-a).
- **Security problems:** do not open an issue. See [SECURITY.md](SECURITY.md).
- **Larger changes:** open an issue first so we can agree on the approach.
- **First contribution:** pick an issue labelled
  [good first issue](https://github.com/azharudh33n/runner-tray/labels/good%20first%20issue) and say
  in a comment that you are working on it.

## Set up

You need Windows 10 or 11 and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
git clone https://github.com/azharudh33n/runner-tray.git
```

```bash
dotnet build RunnerTray.sln -c Release
```

```bash
dotnet run --project src/RunnerTray -- --demo
```

`--demo` shows made-up data, so you need no GitHub account.

| Command | Purpose |
|---|---|
| `RunnerTray.exe --demo` | Made-up data, no account needed |
| `RunnerTray.exe --demo --lang de` | Demo in one language for this start: `en`, `de`, `es`, `fr`, `ja`, or `qps-ploc` (pseudo-localization) |
| `RunnerTray.exe --team-screen` | Opens the team screen at start |
| `RunnerTray.exe --selftest` | Opens every window once and exits. Exit code 0 means OK. |
| `RunnerTray.exe --screenshot docs` | Renders the README and user guide images from demo data |
| `RunnerTray.exe --screenshot docs --lang de` | Renders `popup-de.png` and `settings-de.png` in one language |

## Project layout

| Path | Contents |
|---|---|
| `src/RunnerTray.Core/ApiClient.cs` | GitHub REST client: request queue, ETag cache, rate limits, retries |
| `src/RunnerTray.Core/GitHubSource.cs` | Reads runs, repositories and runners |
| `src/RunnerTray.Core/PullRequestSource.cs` | Reads My pull requests |
| `src/RunnerTray.Core/DeviceFlow.cs` | Sign in with GitHub (device flow) |
| `src/RunnerTray.Core/SignedInTokenSource.cs` | Token storage and refresh |
| `src/RunnerTray.Core/PollPolicy.cs` | When to refresh |
| `src/RunnerTray/TrayApp.cs` | Tray icon, scheduling, notifications, menu |
| `src/RunnerTray/PopupForm.cs` | The panel |
| `src/RunnerTray/SignInForm.cs`, `SettingsForm.cs`, `DiagnosticsForm.cs`, `TeamScreenForm.cs` | Windows |
| `src/RunnerTray*/Strings*.resx`, `src/RunnerTray.Core/Lang.cs` | Translated text and the language setting |
| `tests/RunnerTray.Tests` | Unit and scenario tests with a fake GitHub |
| `tests/RunnerTray.UiTests` | UI Automation and Axe.Windows tests of the real app |

The user documentation is in [docs/USER-GUIDE.md](docs/USER-GUIDE.md). When you change a feature,
setting or message, update the user guide too. Keep the README short: it links to the user guide.

## Rules for code

- Build with no warnings: analyzers run with warnings as errors.
- Add or update tests in `tests/RunnerTray.Tests` for logic, and `tests/RunnerTray.UiTests` for
  windows and accessibility.
- UI tests open real windows and take the keyboard focus, so they run only on CI. A plain
  `dotnet test` on your PC skips them. To run them anyway, set `RUNNERTRAY_UI_TESTS=1` and leave the
  PC alone while they run, or start CI for your branch: `gh workflow run build.yml --ref <branch>`.
  CI keeps the test results and screenshots as a download (ui-results-and-screenshots).
- Keep RunnerTray **read-only** on GitHub. Do not add permissions to the GitHub App without an issue
  that explains why.
- Follow GitHub's API rules: one request at a time through `ApiClient`, conditional requests, and
  respect rate limits.
- Accessibility is required: keyboard access, screen reader names, status shown with shape and words,
  contrast of at least 4.5:1. The Axe.Windows test must pass.
- Write user-facing text in plain, short sentences. See the voice section in the
  [brand guidelines](docs/brand/README.md#5-voice).
- Put user-facing text in `Strings.resx` (the app's, or Core's for text the logic makes), never in code, and add
  the key to every `Strings.LANGUAGE.resx`. Log lines and the Diagnostics report stay in English. See
  [Translating RunnerTray](docs/TRANSLATION.md).

## Translations

The German, Spanish, French and Japanese texts are machine translations, and corrections are welcome. To fix a
text or add a language, follow [Translating RunnerTray](docs/TRANSLATION.md): change `Strings.LANGUAGE.resx` in
`src/RunnerTray` and `src/RunnerTray.Core`, then run the tests. `TranslationTests` checks that every language has
every key, the same placeholders and one access key; the UI tests check that Settings still fits in German and in
pseudo-localization (`--lang qps-ploc`).

Run everything before you open a pull request:

```bash
dotnet test RunnerTray.sln -c Release
```

If you change the UI, regenerate the screenshots:

```bash
dotnet run --project src/RunnerTray -c Release -- --screenshot docs
```

## Website

The website (https://runnertray.wx8.org/) is in `site/`. A Cloudflare Worker in `site-worker/`
serves it and adds `/download`, which redirects to the newest installer on GitHub Releases.

```bash
pwsh tools/build-site.ps1
```

```bash
npx wrangler dev --var DEV:1
```

If you change the share image template (`tools/og/og.html`), render it again:

```bash
pwsh tools/render-og.ps1
```

## Releases

Push a tag such as `v1.3.1`. The [Release workflow](.github/workflows/release.yml) runs the tests,
builds the installers and portable zips for x64 and ARM64 with [Velopack](https://velopack.io), and
publishes the GitHub release that installed copies update from.

## Pull requests

- One topic per pull request, with a clear title and description.
- Update `CHANGELOG.md` under an "Unreleased" heading.
- By contributing, you agree that your contribution is licensed under the [MIT license](LICENSE).
- The RunnerTray name and logo are not covered by the MIT license; see [TRADEMARKS.md](TRADEMARKS.md).

## Conduct

Everyone taking part follows the [Code of Conduct](CODE_OF_CONDUCT.md).
