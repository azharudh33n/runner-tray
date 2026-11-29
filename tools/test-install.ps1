# End-to-end test of the update that every RunnerTray 0.9.9 user gets, with the real installers:
#
#   1. Install the real 0.9.9 (its Setup.exe from the GitHub release v0.9.9).
#   2. Give it the profile of a real 0.9.9 user: config.json in the exact 0.9.9 shape, a sign-in in
#      Windows Credential Manager in the 0.9.9 shape, Start with Windows on, and the "turned off in
#      Task Manager" mark.
#   3. Let 0.9.9's own updater find, download and apply the new version (RUNNERTRAY_UPDATE_DIR, which
#      0.9.9 reads, points it at a local folder with the new release and the 0.9.9 full package, so the
#      delta from 0.9.9 can be used).
#   4. Start the new version and check that the user's settings, sign-in and Start with Windows choice
#      are unchanged.
#   5. Uninstall the way Settings > Apps does, and check that nothing is left behind.
#   6. With -NewSetup: a new install for a new user turns Start with Windows on and shows the welcome
#      window; Setup.exe over that copy keeps Start with Windows off, or on with the Task Manager mark,
#      and shows no welcome window.
#
# RunnerTray gets no network access during the test (a proxy that does not exist, and a firewall rule
# when the firewall is on): GitHub would reject the made-up sign-in and RunnerTray would then delete it.
#
# Runs in the Release workflow on a clean Windows runner. It installs into the current user's
# profile, so only run it locally if you are fine with RunnerTray being installed and removed.
#
#   pwsh tools/test-install.ps1 -OldSetup v099/RunnerTray-win-Setup.exe -NewReleases feed -NewVersion 1.3.0 `
#       -NewSetup releases/RunnerTray-win-Setup.exe
param(
    [Parameter(Mandatory)] [string]$OldSetup,
    [Parameter(Mandatory)] [string]$NewReleases,
    [Parameter(Mandatory)] [string]$NewVersion,
    [string]$OldVersion = '0.9.9',
    [string]$NewSetup = ''
)

$ErrorActionPreference = 'Stop'
$root = Join-Path $env:LOCALAPPDATA 'RunnerTray'
$data = Join-Path $env:LOCALAPPDATA 'RunnerTray-data'
$settings = Join-Path $env:APPDATA 'RunnerTray'
$configFile = Join-Path $settings 'config.json'
$launcher = Join-Path $root 'RunnerTray.exe'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\RunnerTray'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$approvedKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run'
$shortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\RunnerTray.lnk'
$credentialTarget = 'RunnerTray:github'
$welcomeTitle = 'Welcome to RunnerTray' # Strings.resx WelcomeTitle; the runner uses English
$firewallRule = 'RunnerTray install test: no network'
$turnedOffInTaskManager = [byte[]](3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)
$failures = New-Object System.Collections.Generic.List[string]

# Windows Credential Manager the way RunnerTray uses it (generic credential, UTF-16 text), and the titles
# of RunnerTray's visible windows.
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public static class InstallTest
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public string TargetName;
        public string Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWriteW(ref Credential credential, int flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);

    public static void WriteSecret(string target, string value)
    {
        var bytes = Encoding.Unicode.GetBytes(value);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new Credential { Type = 1, TargetName = target, CredentialBlobSize = (uint)bytes.Length, CredentialBlob = blob, Persist = 2, UserName = "RunnerTray" };
            if (!CredWriteW(ref credential, 0)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            Marshal.FreeHGlobal(blob);
        }
    }

    public static string ReadSecret(string target)
    {
        IntPtr buffer;
        if (!CredReadW(target, 1, 0, out buffer)) return null;
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(buffer);
            return Marshal.PtrToStringUni(credential.CredentialBlob, (int)credential.CredentialBlobSize / 2);
        }
        finally
        {
            CredFree(buffer);
        }
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr window, StringBuilder text, int max);

    public static string[] WindowTitles(string processName)
    {
        var ids = new HashSet<uint>();
        foreach (var process in Process.GetProcessesByName(processName))
        {
            ids.Add((uint)process.Id);
            process.Dispose();
        }

        var titles = new List<string>();
        EnumWindows((window, parameter) =>
        {
            uint id;
            GetWindowThreadProcessId(window, out id);
            if (ids.Contains(id) && IsWindowVisible(window))
            {
                var text = new StringBuilder(512);
                GetWindowTextW(window, text, text.Capacity);
                if (text.Length > 0) titles.Add(text.ToString());
            }
            return true;
        }, IntPtr.Zero);
        return titles.ToArray();
    }
}
'@

function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Host "  ok    $what" } else { Write-Host "  FAIL  $what"; $failures.Add($what) }
}

function Wait-Until([scriptblock]$condition, [int]$seconds, [string]$what) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if (& $condition) { return $true }
        Start-Sleep -Milliseconds 500
    }
    Write-Host "  timed out waiting for: $what"
    return $false
}

# Starts a program and waits for it, at most $seconds: an installer that shows a dialog must not hang the job.
function Run-Program([string]$file, [string[]]$arguments, [int]$seconds = 300) {
    $p = Start-Process $file -ArgumentList $arguments -PassThru
    $null = $p.Handle # keeps the process handle, so ExitCode is available after the exit
    if (-not $p.WaitForExit($seconds * 1000)) {
        Write-Host "  $file did not finish in $seconds s; stopping it"
        $p.Kill($true)
        return -1
    }
    return $p.ExitCode
}

function Installed-Version {
    # Velopack's manifest of the installed package.
    $manifest = Join-Path $root 'current\sq.version'
    if (-not (Test-Path $manifest)) { return $null }
    $m = [regex]::Match((Get-Content $manifest -Raw), '<version>([^<]+)</version>')
    return $(if ($m.Success) { $m.Groups[1].Value } else { $null })
}

# Toast notifications (Microsoft.Toolkit.Uwp.Notifications) register each app identity (AUMID) under
# HKCU\Software\Classes\AppUserModelId, with a click handler under HKCU\Software\Classes\CLSID that starts
# RunnerTray.exe, and an icon in %LOCALAPPDATA%\ToastNotificationManagerCompat\Apps.
function Toast-Registrations {
    $ids = 'HKCU:\Software\Classes\AppUserModelId'
    if (-not (Test-Path $ids)) { return @() }
    foreach ($key in Get-ChildItem $ids) {
        $clsid = (Get-ItemProperty $key.PSPath -Name CustomActivator -ErrorAction SilentlyContinue).CustomActivator
        if (-not $clsid) { continue }
        $server = "HKCU:\Software\Classes\CLSID\$clsid\LocalServer32"
        $command = (Get-ItemProperty $server -ErrorAction SilentlyContinue).'(default)'
        if ($command -and $command -like "*$root*" -and $command -like '*-ToastActivated*') {
            [pscustomobject]@{ Key = $key.PSPath; Clsid = "HKCU:\Software\Classes\CLSID\$clsid"; Name = $key.PSChildName }
        }
    }
}

function Stop-RunnerTray {
    Get-Process RunnerTray -ErrorAction SilentlyContinue | Stop-Process -Force
    [void](Wait-Until { -not (Get-Process RunnerTray -ErrorAction SilentlyContinue) } 20 'RunnerTray stopped')
    Start-Sleep -Seconds 1
}

function Start-RunnerTray {
    Start-Process $launcher
    return (Wait-Until { Get-Process RunnerTray -ErrorAction SilentlyContinue } 30 'RunnerTray running')
}

function Run-Value { (Get-ItemProperty $runKey -Name RunnerTray -ErrorAction SilentlyContinue).RunnerTray }

function Approved-Mark { (Get-ItemProperty $approvedKey -Name RunnerTray -ErrorAction SilentlyContinue).RunnerTray }

function Same-Bytes($a, $b) { ($null -eq $a -and $null -eq $b) -or ($null -ne $a -and $null -ne $b -and [Convert]::ToBase64String([byte[]]$a) -eq [Convert]::ToBase64String([byte[]]$b)) }

function Set-StartupValues([string]$run, [byte[]]$mark) {
    New-Item -Path $runKey -Force -ErrorAction SilentlyContinue | Out-Null
    New-Item -Path $approvedKey -Force -ErrorAction SilentlyContinue | Out-Null
    if ($run) { New-ItemProperty -Path $runKey -Name RunnerTray -Value $run -Force | Out-Null }
    else { Remove-ItemProperty -Path $runKey -Name RunnerTray -ErrorAction SilentlyContinue }
    if ($mark) { New-ItemProperty -Path $approvedKey -Name RunnerTray -PropertyType Binary -Value $mark -Force | Out-Null }
    else { Remove-ItemProperty -Path $approvedKey -Name RunnerTray -ErrorAction SilentlyContinue }
}

function Welcome-Shown { @([InstallTest]::WindowTitles('RunnerTray') | Where-Object { $_ -eq $welcomeTitle }).Count -gt 0 }

function Uninstall-And-Check([string]$when) {
    $toasts = @(Toast-Registrations)
    $uninstall = (Get-ItemProperty $uninstallKey -ErrorAction SilentlyContinue).QuietUninstallString
    Check ([bool]$uninstall) "$($when): Settings > Apps has an uninstall command"
    if ($uninstall) {
        $exe, $rest = $uninstall -split '"\s+', 2
        $code = Run-Program $exe.Trim('"') @($rest)
        Check ($code -eq 0) "$($when): uninstaller exit code 0 (was $code)"
    }

    Check (Wait-Until { -not (Get-Process RunnerTray -ErrorAction SilentlyContinue) } 20 'app stopped') "$($when): app is not running"
    Check (Wait-Until { -not (Test-Path $root) } 30 'install folder removed') "$($when): install folder removed"
    Check (-not (Test-Path $uninstallKey)) "$($when): Settings > Apps entry removed"
    Check (-not (Test-Path $shortcut)) "$($when): Start menu shortcut removed"
    Check ($null -eq (Run-Value)) "$($when): Start with Windows removed"
    Check ($null -eq (Approved-Mark)) "$($when): Task Manager startup mark removed"
    Check ($null -eq [InstallTest]::ReadSecret($credentialTarget)) "$($when): sign-in removed from Credential Manager"
    Check (-not (Test-Path $data)) "$($when): cache, logs and last data removed"
    Check (@(Toast-Registrations).Count -eq 0) "$($when): toast registration removed (AppUserModelId)"
    Check (@($toasts | Where-Object { Test-Path $_.Clsid }).Count -eq 0) "$($when): toast click handler removed (CLSID)"
    $toastIcons = Join-Path $env:LOCALAPPDATA 'ToastNotificationManagerCompat\Apps'
    Check (@($toasts | Where-Object { $_.Name -notmatch '[\\/]' -and (Test-Path (Join-Path $toastIcons $_.Name)) }).Count -eq 0) "$($when): toast icon folder removed"
    Check (Test-Path $settings) "$($when): settings kept for a reinstall (by design)"
}

Write-Host "0. No network for RunnerTray"
# .NET reads these before the system proxy: every GitHub request fails at once, like an offline PC.
$env:HTTPS_PROXY = 'http://127.0.0.1:9'
$env:HTTP_PROXY = 'http://127.0.0.1:9'
$env:ALL_PROXY = 'http://127.0.0.1:9'
Remove-Item Env:NO_PROXY, Env:GH_TOKEN, Env:GITHUB_TOKEN -ErrorAction SilentlyContinue # only the saved sign-in may be used
try {
    foreach ($exe in @($launcher, (Join-Path $root 'current\RunnerTray.exe'))) {
        New-NetFirewallRule -DisplayName $firewallRule -Direction Outbound -Program $exe -Action Block -ErrorAction Stop | Out-Null
    }
    Write-Host "  firewall rules added"
} catch {
    Write-Host "  no firewall rule ($($_.Exception.Message)); the proxy alone blocks the network"
}

try {
    Write-Host "1. Install RunnerTray $OldVersion (real installer)"
    Stop-RunnerTray
    $code = Run-Program (Resolve-Path $OldSetup).Path @('--silent')
    Check ($code -eq 0) "$OldVersion Setup.exe exit code 0 (was $code)"
    Check ((Installed-Version) -eq $OldVersion) "installed version is $OldVersion (is $(Installed-Version))"
    Check (Test-Path $uninstallKey) 'Settings > Apps entry exists'
    Check (Test-Path $shortcut) 'Start menu shortcut exists'
    Check (Test-Path $launcher) 'stable launcher exists'
    # Setup.exe may start the app; let it finish its first start (it writes config.json) before the profile is replaced.
    if (Wait-Until { Get-Process RunnerTray -ErrorAction SilentlyContinue } 15 'Setup.exe starts the app') {
        [void](Wait-Until { Test-Path $configFile } 20 'config.json of the first start')
    }
    Stop-RunnerTray

    Write-Host "2. The profile of a 0.9.9 user"
    # config.json exactly as 0.9.9 writes it (AppConfig of v0.9.9, camelCase, indented): no accounts, both
    # notifications off. Repositories and owner must survive the move into the first account.
    $owner = 'runnertray-ci-org'
    $repos = @('web', 'api', 'mobile')
    New-Item -ItemType Directory -Force $settings | Out-Null
    [IO.File]::WriteAllText($configFile, @"
{
  "owner": "$owner",
  "repos": [
    "web",
    "api",
    "mobile"
  ],
  "lookbackDays": 2,
  "runCount": 15,
  "refreshSeconds": 60,
  "showSelfHostedRunners": true,
  "runnerNameFilter": "",
  "dockerJobLabel": "",
  "dockerWorkDir": "/actions-runner/_work",
  "notifyOnFailure": false,
  "notifyOnSuccess": false,
  "autoUpdate": true
}
"@)
    # The sign-in as 0.9.9 saves it: TokenSet serialized by System.Text.Json (no Host, no Pasted), valid for hours,
    # so no refresh is due during the test.
    $now = [DateTimeOffset]::UtcNow
    $tokenJson = '{"AccessToken":"ghu_RunnerTrayInstallTest0000000000000000","RefreshToken":"ghr_RunnerTrayInstallTest0000000000000000000000000000000000000000000000000000000000000000","AccessExpires":"' +
        $now.AddHours(8).ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'") + '","RefreshExpires":"' + $now.AddDays(180).ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'") + '"}'
    [InstallTest]::WriteSecret($credentialTarget, $tokenJson)
    # Start with Windows as 0.9.9 writes it, then turned off in Task Manager.
    $runBefore = "`"$launcher`""
    Set-StartupValues $runBefore $turnedOffInTaskManager
    Check ([InstallTest]::ReadSecret($credentialTarget) -eq $tokenJson) 'sign-in saved in Credential Manager'

    Write-Host "3. Update with $OldVersion's own updater"
    $env:RUNNERTRAY_UPDATE_DIR = (Resolve-Path $NewReleases).Path
    Check (Start-RunnerTray) "$OldVersion starts from the stable launcher"
    # 0.9.9 logs "Update VERSION downloaded." when the package is complete (%LOCALAPPDATA%\RunnerTray-data\logs).
    $downloaded = Wait-Until {
        (Test-Path (Join-Path $root "packages\RunnerTray-$NewVersion-full.nupkg")) -and
        [bool](Get-ChildItem (Join-Path $data 'logs') -Filter 'runnertray-*.log' -ErrorAction SilentlyContinue |
            Select-String -Pattern "Update $NewVersion downloaded." -SimpleMatch -ErrorAction SilentlyContinue)
    } 180 'update downloaded'
    Check $downloaded "$OldVersion found and downloaded $NewVersion"
    if (-not $downloaded) {
        Get-ChildItem (Join-Path $data 'logs') -Filter 'runnertray-*.log' -ErrorAction SilentlyContinue | Get-Content -Tail 30 | ForEach-Object { Write-Host "  log: $_" }
    }
    Stop-RunnerTray
    Remove-Item Env:RUNNERTRAY_UPDATE_DIR
    Check ([InstallTest]::ReadSecret($credentialTarget) -eq $tokenJson) "sign-in unchanged while $OldVersion ran"
    if ($downloaded) {
        $code = Run-Program (Join-Path $root 'Update.exe') @('apply', '--norestart')
        Check ($code -eq 0) "Update.exe apply exit code 0 (was $code)"
    }
    Check ((Installed-Version) -eq $NewVersion) "installed version is $NewVersion (is $(Installed-Version))"
    # For the log: whether Velopack used the delta package from 0.9.9 or the full package.
    Get-ChildItem $root -Filter '*.log' -Recurse -ErrorAction SilentlyContinue |
        Select-String -Pattern 'delta' -SimpleMatch -ErrorAction SilentlyContinue | Select-Object -Last 5 |
        ForEach-Object { Write-Host "  velopack: $($_.Line.Trim())" }

    Write-Host "4. Start the new version: the 0.9.9 user's choices are kept"
    Check (Start-RunnerTray) 'updated app starts'
    Check (Wait-Until { Test-Path $data } 20 'data folder') 'data folder created'
    Check (Wait-Until { @(Toast-Registrations).Count -gt 0 } 30 'toast registration') 'toast notifications registered'
    $lastVersion = Join-Path $data 'last-version.txt'
    Check (Wait-Until { (Test-Path $lastVersion) -and (Get-Content $lastVersion -Raw).Trim() -eq $NewVersion } 30 'last-version.txt') "last-version.txt says $NewVersion"
    Start-Sleep -Seconds 10 # the first refreshes run (and fail: no network); nothing may change the profile
    Check (-not (Welcome-Shown)) 'no welcome window after the update'
    $config = Get-Content $configFile -Raw | ConvertFrom-Json
    $account = if ($config.accounts) { $config.accounts[0] } else { $config } # the file keeps the 0.9.9 shape until the next save
    Check ($account.owner -eq $owner) "account owner kept ($($account.owner))"
    Check ((@($account.repos) -join ',') -eq ($repos -join ',')) "repositories kept ($(@($account.repos) -join ','))"
    Check ($config.notifyOnFailure -eq $false -and $config.notifyOnSuccess -eq $false) 'notifications still off'
    Check ([InstallTest]::ReadSecret($credentialTarget) -eq $tokenJson) 'sign-in still in Credential Manager and unchanged'
    Check ((Run-Value) -eq $runBefore) "Start with Windows entry unchanged ($(Run-Value))"
    Check (Same-Bytes (Approved-Mark) $turnedOffInTaskManager) 'Task Manager mark ("turned off") unchanged'

    Write-Host "5. Uninstall the way Settings > Apps does; nothing left behind"
    Uninstall-And-Check 'after the update'

    if ($NewSetup) {
        Write-Host "6. New install for a new user, then Setup.exe over that copy"
        Remove-Item $settings -Recurse -Force -ErrorAction SilentlyContinue
        Set-StartupValues $null $null
        $setup = (Resolve-Path $NewSetup).Path
        $code = Run-Program $setup @('--silent')
        Check ($code -eq 0) "new install: Setup.exe exit code 0 (was $code)"
        Check ((Installed-Version) -eq $NewVersion) "new install: version $NewVersion (is $(Installed-Version))"
        Check ((Run-Value) -eq "`"$launcher`"") "new install: Start with Windows on ($(Run-Value))"
        Check ($null -eq (Approved-Mark)) 'new install: no Task Manager mark'
        if (-not (Get-Process RunnerTray -ErrorAction SilentlyContinue)) { [void](Start-RunnerTray) }
        Check (Wait-Until { Welcome-Shown } 30 'welcome window') 'new install: welcome window on the first start'
        Check (Wait-Until { Test-Path $configFile } 20 'config.json') 'new install: settings file created'
        Stop-RunnerTray

        # The user turned Start with Windows off, then runs Setup.exe again.
        Set-StartupValues $null $null
        $code = Run-Program $setup @('--silent')
        Check ($code -eq 0) "Setup.exe again: exit code 0 (was $code)"
        Check ($null -eq (Run-Value)) 'Setup.exe again: Start with Windows stays off'
        Stop-RunnerTray

        # The user turned it off in Task Manager, then runs Setup.exe again.
        Set-StartupValues "`"$launcher`"" $turnedOffInTaskManager
        $code = Run-Program $setup @('--silent')
        Check ($code -eq 0) "Setup.exe a third time: exit code 0 (was $code)"
        Check ((Run-Value) -eq "`"$launcher`"") 'Setup.exe a third time: Start with Windows entry kept'
        Check (Same-Bytes (Approved-Mark) $turnedOffInTaskManager) 'Setup.exe a third time: Task Manager mark kept'
        if (-not (Get-Process RunnerTray -ErrorAction SilentlyContinue)) { [void](Start-RunnerTray) }
        Start-Sleep -Seconds 10
        Check (-not (Welcome-Shown)) 'Setup.exe over an existing copy: no welcome window'

        Uninstall-And-Check 'after the new install'
    }
} finally {
    Stop-RunnerTray
    Remove-NetFirewallRule -DisplayName $firewallRule -ErrorAction SilentlyContinue
    Remove-Item $settings -Recurse -Force -ErrorAction SilentlyContinue
}

if ($failures.Count -gt 0) {
    Write-Host "`n$($failures.Count) check(s) failed:"
    $failures | ForEach-Object { Write-Host "  - $_" }
    exit 1
}
Write-Host "`nAll update, install and uninstall checks passed."
