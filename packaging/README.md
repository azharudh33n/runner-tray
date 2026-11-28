# Packaging

Files for package managers and IT administrators. Nothing here is submitted automatically.

## Group Policy

`policy/` has the Group Policy templates `RunnerTray.admx` and `en-US/RunnerTray.adml`. See
[docs/ADMIN.md](../docs/ADMIN.md#policies-group-policy-and-intune) for the values and how to use them.

## winget

`winget/` has manifest templates for the package `RunnerTray.RunnerTray`:

| File | Content |
|---|---|
| `RunnerTray.RunnerTray.yaml` | Version manifest |
| `RunnerTray.RunnerTray.installer.yaml` | Installers: `RunnerTray-win-Setup.exe` (x64) and `RunnerTray-win-arm64-Setup.exe` (ARM64), user scope, silent switch `--silent` |
| `RunnerTray.RunnerTray.locale.en-US.yaml` | Name, description, links, license |

The installer is the Velopack `Setup.exe` from the GitHub release. It installs for the current
user only, needs no administrator rights, and registers the app as `RunnerTray` in
**Settings > Apps** (the `ProductCode`). RunnerTray updates itself, so winget only installs it.

### Submit a version

Submit only with the owner's OK (see docs/ROADMAP.md).

1. Publish the release with the Release workflow and check that both Setup.exe files are on the
   release page.
2. Install [wingetcreate](https://github.com/microsoft/winget-create):
   `winget install Microsoft.WingetCreate`.
3. Make a GitHub token with the `public_repo` scope for the account that opens the pull request.

**First submission.** Copy the three templates to a new folder and replace the placeholders:

- `{{VERSION}}`: the version without the v, for example `1.1.0`.
- `{{RELEASE_DATE}}`: the release date, for example `2026-12-01`.
- `{{SHA256_X64}}` and `{{SHA256_ARM64}}`: the hashes of the two Setup.exe files from
  `SHA256SUMS.txt` on the release page.

Then check and submit:

```powershell
winget validate --manifest .\manifests
winget settings --enable LocalManifestFiles  # once, as administrator
winget install --manifest .\manifests       # test on a clean PC or in Windows Sandbox
wingetcreate submit --token <token> .\manifests
```

`wingetcreate submit` opens a pull request in
[microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs). A Microsoft bot and a
moderator review it.

**Later versions.** When `RunnerTray.RunnerTray` is in the catalog, wingetcreate updates the
manifests itself and computes the hashes:

```powershell
$v = "1.2.0"
$base = "https://github.com/azharudh33n/runner-tray/releases/download/v$v"
wingetcreate update RunnerTray.RunnerTray --version $v `
  --urls "$base/RunnerTray-win-Setup.exe|x64" "$base/RunnerTray-win-arm64-Setup.exe|arm64" `
  --submit --token <token>
```

Do not submit pre-releases (versions like `1.2.0-beta.1`) to winget.

When the package is in the catalog, change "coming soon" in the main README.

## Not done yet

- Scoop and Chocolatey packages (roadmap 1.1).
