<#
.SYNOPSIS
Installs, updates and uninstalls the setup package.ps1 made, and checks each step and the two zips.

.DESCRIPTION
Runs the setup silently for the current user into a new temporary folder (never over an installed Gatesmith) and
checks: the files match the portable zip, whose names use /; the CLI zip holds the same CLI and the licence; the app
and its uninstall entry have one version (Version, when given); with StartApp, the app opens a window and keeps
running; the "add to PATH" task puts the CLI's folder on the user's PATH and an update without it takes it off, the
rest of PATH as it was (setup writes it back as REG_EXPAND_SZ); the installed CLI runs; uninstalling removes the app,
the shortcut, the entry and the PATH change, and leaves the user's data folder (on a machine without one, a marker
put there) alone. Whatever happens, Gatesmith is uninstalled, the user's PATH put back as it was and a data folder
the check made removed.

.PARAMETER Artifacts
The folder package.ps1 wrote to. Default: artifacts\ in the repository.

.PARAMETER Version
The version the app and its uninstall entry must have, as in Directory.Build.props. Required in CI (CI set).

.PARAMETER StartApp
Also start the installed app. With Auto-connect on (the default) it connects to the only Z-397 plugged in, reads the
reader behind it and keeps that session in the user's history, so CI passes this and a check on a desk does not unless
asked.

.PARAMETER SamplePath
A user PATH to check the setup with instead of the user's own, which is put back afterwards: CI passes an odd one.
#>
param(
    [string] $Artifacts = (Join-Path $PSScriptRoot '..\..\artifacts'),
    [string] $Version = '',
    [switch] $StartApp,
    [string] $SamplePath = ''
)

$ErrorActionPreference = 'Stop'
if ($env:CI -and -not $Version) { throw 'In CI, give the version to check against: -Version.' }
$Artifacts = (Resolve-Path $Artifacts).Path
$setup = Join-Path $Artifacts 'gatesmith-win-x64-setup.exe'
# The AppId in gatesmith.iss.
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{4576C031-A443-4C8C-8BD7-640CDD1AAA99}_is1'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Gatesmith.lnk'
$data = Join-Path $env:LOCALAPPDATA 'Gatesmith'

# The user's PATH as stored, %VARIABLES% unexpanded, and its registry type.
function Get-UserPath {
    $environment = Get-Item 'HKCU:\Environment'
    $value = $environment.GetValue('Path', $null, 'DoNotExpandEnvironmentNames')
    $kind = if ($null -eq $value) { $null } else { $environment.GetValueKind('Path') }
    return @{ Value = $value; Kind = $kind }
}

function Set-UserPath($Path) {
    if ($null -eq $Path.Value) { Remove-ItemProperty 'HKCU:\Environment' -Name Path -ErrorAction SilentlyContinue }
    else { Set-ItemProperty 'HKCU:\Environment' -Name Path -Value $Path.Value -Type $Path.Kind }
}

# Tells running programs, Explorer above all, that the environment changed, as setup does, so none keeps a PATH the
# check put there.
function Send-EnvironmentChange {
    Add-Type -Namespace Gatesmith -Name Native -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)]
public static extern IntPtr SendMessageTimeout(IntPtr window, uint message, UIntPtr wParam, string lParam, uint flags,
    uint timeout, out UIntPtr result);
'@
    $result = [UIntPtr]::Zero
    # HWND_BROADCAST, WM_SETTINGCHANGE, SMTO_ABORTIFHUNG, 5 s.
    $null = [Gatesmith.Native]::SendMessageTimeout([IntPtr]0xffff, 0x1a, [UIntPtr]::Zero, 'Environment', 2, 5000,
        [ref] $result)
}

# The user's PATH has the text it had before the check; setup writes it as REG_EXPAND_SZ.
function Test-PathAsBefore {
    $now = Get-UserPath
    return $now.Value -ceq $pathBefore.Value -and ($now.Kind -eq $pathBefore.Kind -or $now.Kind -eq 'ExpandString')
}

function Install-Gatesmith([string] $Tasks) {
    $process = Start-Process $setup -Wait -PassThru -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES',
        '/NORESTART', "/DIR=`"$folder`"", "/TASKS=`"$Tasks`"")
    if ($process.ExitCode -ne 0) { throw "Setup exited with $($process.ExitCode)" }
}

# Runs the uninstaller and waits for it: it finishes from a copy of itself in the temporary folder.
function Uninstall-Gatesmith {
    $process = Start-Process (Join-Path $folder 'unins000.exe') -Wait -PassThru -ArgumentList @('/VERYSILENT',
        '/SUPPRESSMSGBOXES', '/NORESTART')
    if ($process.ExitCode -ne 0) { throw "Uninstall exited with $($process.ExitCode)" }
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while ((Test-Path $key) -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 250 }
    if (Test-Path $key) { throw 'Uninstall left its entry' }
}

# Starts the installed app, waits up to a minute for its window, and checks it still runs and responds 3 s later
# and wrote no crash report.
function Test-App {
    $started = Get-Date
    $app = Start-Process (Join-Path $folder 'Gatesmith.exe') -PassThru
    $null = $app.Handle # Windows PowerShell gives the exit code only to a process whose handle was read
    try {
        $deadline = $started.AddSeconds(60)
        do { Start-Sleep -Milliseconds 250; $app.Refresh() }
        until ($app.HasExited -or $app.MainWindowHandle -ne 0 -or (Get-Date) -gt $deadline)
        Assert (-not $app.HasExited) "The app exited with $($app.ExitCode) before it showed a window"
        Assert ($app.MainWindowHandle -ne 0) 'The app showed no window within a minute'
        Start-Sleep -Seconds 3
        $app.Refresh()
        Assert (-not $app.HasExited -and $app.Responding) 'The app stopped or hung after it showed its window'
    }
    finally {
        if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force; $app.WaitForExit() }
    }
    $crashes = @(Get-ChildItem -Path $data, (Join-Path ([IO.Path]::GetTempPath()) 'Gatesmith') -Filter 'crash-*.txt' `
        -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -ge $started })
    Assert (-not $crashes.Count) "The app wrote $($crashes.FullName -join ', ')"
}

function Assert([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

function Get-ZipEntries([string] $Zip) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Zip)
    try { return @($archive.Entries | ForEach-Object { $_.FullName }) } finally { $archive.Dispose() }
}

if (Test-Path $key) { throw 'Gatesmith is installed on this machine: uninstall it before checking the setup.' }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$folder = Join-Path ([IO.Path]::GetTempPath()) ('gatesmith-install-' + [guid]::NewGuid().ToString('N'))
$cliFolder = Join-Path $folder 'cli'
$userPath = Get-UserPath
$hadData = Test-Path $data
$marker = Join-Path $data ('gatesmith-check-' + [guid]::NewGuid().ToString('N'))
$unpacked = Join-Path ([IO.Path]::GetTempPath()) ('gatesmith-zips-' + [guid]::NewGuid().ToString('N'))
try {
    if ($SamplePath) { Set-UserPath @{ Value = $SamplePath; Kind = 'ExpandString' } }
    $pathBefore = Get-UserPath
    $portableZip = Join-Path $Artifacts 'gatesmith-win-x64.zip'
    $cliZip = Join-Path $Artifacts 'gatesmith-cli-win-x64.zip'
    $named = @(Get-ZipEntries $portableZip | Where-Object { $_ -like '*\*' })
    Assert (-not $named.Count) "The portable zip names entries with \: $($named -join ', ')"
    $cliEntries = @(Get-ZipEntries $cliZip | Sort-Object)
    Assert (($cliEntries -join ',') -eq 'gatesmith.exe,LICENSE.txt') "The CLI zip holds $($cliEntries -join ', ')"
    [IO.Compression.ZipFile]::ExtractToDirectory($portableZip, "$unpacked\portable")
    [IO.Compression.ZipFile]::ExtractToDirectory($cliZip, "$unpacked\cli")
    $portableApp = Join-Path $unpacked 'portable\Gatesmith'
    $expected = @(Get-ChildItem -LiteralPath $portableApp -File -Recurse -Name | Sort-Object)

    if (-not $hadData) {
        New-Item -ItemType Directory -Path $data | Out-Null
        Set-Content -LiteralPath $marker -Value 'The user''s data: uninstalling must keep it.'
    }

    Install-Gatesmith 'addtopath'
    $installed = @(Get-ChildItem -LiteralPath $folder -File -Recurse -Name |
        Where-Object { $_ -notlike 'unins000.*' } | Sort-Object)
    Assert (-not (Compare-Object $expected $installed)) "Installed files differ: $($installed -join ', ')"
    foreach ($file in $expected) {
        $same = (Get-FileHash (Join-Path $folder $file)).Hash -eq (Get-FileHash (Join-Path $portableApp $file)).Hash
        Assert $same "Installed $file differs from the portable zip's"
    }
    $same = (Get-FileHash "$cliFolder\gatesmith.exe").Hash -eq (Get-FileHash "$unpacked\cli\gatesmith.exe").Hash
    Assert $same "The CLI zip's gatesmith.exe differs from the installed one"
    $entry = Get-ItemProperty $key
    $appVersion = ((Get-Item (Join-Path $folder 'Gatesmith.exe')).VersionInfo.ProductVersion -split '\+')[0]
    Assert ($entry.DisplayName -eq 'Gatesmith') "Uninstall entry named $($entry.DisplayName)"
    Assert ($entry.DisplayVersion -eq $appVersion) "Entry has $($entry.DisplayVersion), the app $appVersion"
    Assert (-not $Version -or $appVersion -eq $Version) "The app is $appVersion, not $Version"
    Assert (Test-Path $shortcut) 'No Start menu shortcut'
    Assert (((Get-UserPath).Value -split ';') -contains $cliFolder) 'The CLI folder is not on PATH'
    & (Join-Path $cliFolder 'gatesmith.exe') --help | Out-Null
    Assert ($LASTEXITCODE -eq 0) "The installed CLI exited with $LASTEXITCODE"
    if ($StartApp) { Test-App }

    Install-Gatesmith ''
    Assert (Test-PathAsBefore) 'An update without the task did not put PATH back as it was'

    Install-Gatesmith 'addtopath'
    Uninstall-Gatesmith
    Assert (-not (Test-Path (Join-Path $folder 'Gatesmith.exe'))) 'Uninstall left the app'
    Assert (-not (Test-Path $shortcut)) 'Uninstall left the shortcut'
    Assert (Test-PathAsBefore) 'Uninstall did not put PATH back'
    Assert (Test-Path $(if ($hadData) { $data } else { $marker })) 'Uninstall touched the user data folder'
    "Setup checked ($appVersion): zips, install, files, version, shortcut, PATH, CLI, update, uninstall" +
        $(if ($StartApp) { ', app.' } else { '; the app not started.' })
}
finally {
    $uninstalled = $true
    try { if (Test-Path $key) { Uninstall-Gatesmith } }
    catch {
        $uninstalled = $false
        Write-Warning "Could not uninstall the checked Gatesmith from $folder (left there): $_"
    }
    $now = Get-UserPath
    if ($now.Value -cne $userPath.Value -or $now.Kind -ne $userPath.Kind) {
        Set-UserPath $userPath
        Send-EnvironmentChange
        if (-not $SamplePath) { Write-Warning 'PATH was put back as it was before the check.' }
    }
    $made = @($unpacked)
    if ($uninstalled) { $made += $folder }
    if (-not $hadData) { $made += $data }
    foreach ($path in $made) {
        try { if (Test-Path $path) { Remove-Item -LiteralPath $path -Recurse -Force } }
        catch { Write-Warning "Could not remove $path, which the check made: $_" }
    }
}
