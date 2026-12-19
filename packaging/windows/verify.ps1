<#
.SYNOPSIS
Installs, updates and uninstalls the setup package.ps1 made, and checks each step and the two zips.

.DESCRIPTION
Runs the setup silently for the current user into a new temporary folder (never over an installed Gatesmith) and
checks: the files match the portable zip, whose names use /; the CLI zip holds the same CLI and the licence; the app
and its uninstall entry have one version (Version, when given); with StartApp, the app opens a window and keeps
running; the "add to PATH" task puts the CLI's folder on the user's PATH, an update with it leaves PATH as it is and
an update without it takes the folder off, the rest of PATH as it was (setup writes it back as REG_EXPAND_SZ); the
installed CLI runs; uninstalling removes the app, the shortcut, the entry and the PATH change, and leaves the user's
data folder (on a machine without one, a marker put there) alone.

Each setup and uninstall run writes a log; when the check fails, the latest is shown and all are kept. Afterwards,
pass or fail, it uninstalls Gatesmith (if it cannot, it warns and leaves it installed), puts the user's PATH back as
it was and removes the folders it made. Until PATH is back it stays saved in %TMP%\gatesmith-check-path.xml: a
check that was killed leaves that file, and the next one refuses to start until it is dealt with.

.PARAMETER Artifacts
The folder package.ps1 wrote to. Default: artifacts\ in the repository.

.PARAMETER Version
The version the app and its uninstall entry must have, the one the build got from the git tags. Required in CI (CI
set).

.PARAMETER StartApp
Also start the installed app. With Auto-connect on (the default) it connects to the only Z-397 plugged in, reads the
reader behind it and keeps that session in the user's history, so CI passes this and a check on a desk does not unless
asked.

.PARAMETER SamplePath
A user PATH to check the setup with instead of the user's own, which is put back afterwards: CI passes one with an
unexpanded %USERPROFILE%, an empty entry and a trailing \ and ;. With it, the check also gives setup a PATH it cannot
read (a binary value), which it must leave alone, exiting with 20.
#>
param(
    [string] $Artifacts = (Join-Path $PSScriptRoot '..\..\artifacts'),
    [string] $Version = '',
    [switch] $StartApp,
    [string] $SamplePath = ''
)

$ErrorActionPreference = 'Stop'
if ($env:CI -and -not $Version) { throw 'In CI, give the version to check against: -Version.' }
$Artifacts = (Resolve-Path -LiteralPath $Artifacts).Path
$setup = Join-Path $Artifacts 'gatesmith-win-x64-setup.exe'
# The AppId in gatesmith.iss.
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{4576C031-A443-4C8C-8BD7-640CDD1AAA99}_is1'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Gatesmith.lnk'
$data = Join-Path $env:LOCALAPPDATA 'Gatesmith'
$temp = [IO.Path]::GetTempPath()
$savedPath = Join-Path $temp 'gatesmith-check-path.xml'

# The user's PATH as stored, %VARIABLES% unexpanded, and its registry type.
function Get-UserPath {
    $environment = Get-Item 'HKCU:\Environment'
    $value = $environment.GetValue('Path', $null, 'DoNotExpandEnvironmentNames')
    $kind = if ($null -eq $value) { $null } else { $environment.GetValueKind('Path') }
    return @{ Value = $value; Kind = $kind }
}

function Set-UserPath($Path) {
    if ($null -eq $Path.Value) { Remove-ItemProperty 'HKCU:\Environment' -Name Path }
    else { Set-ItemProperty 'HKCU:\Environment' -Name Path -Value $Path.Value -Type $Path.Kind }
}

# Tells running programs, Explorer above all, that the environment changed, as setup does, so none keeps a PATH the
# check put there: .NET broadcasts it on every write to a user variable, even deleting one that does not exist.
function Send-EnvironmentChange { [Environment]::SetEnvironmentVariable('GatesmithCheckNothing', $null, 'User') }

# The user's PATH has the text it had before the check; setup writes it as REG_EXPAND_SZ.
function Test-PathAsBefore {
    $now = Get-UserPath
    return $now.Value -ceq $pathBefore.Value -and ($now.Kind -eq $pathBefore.Kind -or $now.Kind -eq 'ExpandString')
}

function Test-CliOnPath { return ((Get-UserPath).Value -split ';') -contains $cliFolder }

# A new log file for a setup or uninstall run; the latest is shown if the check fails.
function New-Log([string] $Name) {
    $script:runs++
    $script:lastLog = Join-Path $logs ("{0:D2}-$Name.log" -f $script:runs)
    return $script:lastLog
}

# Without Tasks, setup chooses the tasks the last install chose, as an update through the wizard does.
function Install-Gatesmith($Tasks, [int] $Expect = 0) {
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/DIR=`"$folder`"", "/LOG=`"$(New-Log setup)`"")
    if ($null -ne $Tasks) { $arguments += "/TASKS=`"$Tasks`"" }
    $process = Start-Process $setup -Wait -PassThru -ArgumentList $arguments
    if ($process.ExitCode -ne $Expect) { throw "Setup exited with $($process.ExitCode), not $Expect" }
}

# Runs the uninstaller and waits for it: it finishes from a copy of itself in the temporary folder.
function Uninstall-Gatesmith {
    $process = Start-Process (Join-Path $folder 'unins000.exe') -Wait -PassThru -ArgumentList @('/VERYSILENT',
        '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$(New-Log uninstall)`"")
    if ($process.ExitCode -ne 0) { throw "Uninstall exited with $($process.ExitCode)" }
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while ((Test-Path $key) -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 250 }
    if (Test-Path $key) { throw 'Uninstall left its entry' }
}

# Starts the installed app, waits up to a minute for its window, and checks it still runs, shows it and responds 3 s
# later; then stops it, which must take at most 10 s, and checks it wrote no crash report (one it wrote is quoted in
# the failure).
function Test-App {
    $started = Get-Date
    $app = Start-Process $appExe -PassThru
    $null = $app.Handle # Windows PowerShell gives the exit code only to a process whose handle was read
    try {
        $deadline = $started.AddSeconds(60)
        do { Start-Sleep -Milliseconds 250; $app.Refresh() }
        until ($app.HasExited -or $app.MainWindowHandle -ne 0 -or (Get-Date) -gt $deadline)
        $problem = @(
            if ($app.HasExited) { "The app exited with $($app.ExitCode) before it showed a window." }
            elseif ($app.MainWindowHandle -eq 0) { 'The app showed no window within a minute.' }
            else {
                Start-Sleep -Seconds 3
                $app.Refresh()
                if ($app.HasExited -or $app.MainWindowHandle -eq 0 -or -not $app.Responding) {
                    'The app stopped, closed its window or hung once it showed it.'
                }
            })
    }
    finally {
        if (-not $app.HasExited) {
            Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue
            if (-not $app.WaitForExit(10000)) { $problem += "Could not stop the app (process $($app.Id))." }
        }
    }
    $folders = @($data, (Join-Path $temp 'Gatesmith')) | Where-Object { Test-Path -LiteralPath $_ }
    foreach ($crash in @(Get-ChildItem -LiteralPath $folders -Filter 'crash-*.txt' |
            Where-Object { $_.LastWriteTime -ge $started })) {
        $problem += "It wrote $($crash.FullName):`n$(Get-Content -Raw -LiteralPath $crash.FullName)"
    }
    Assert (-not $problem.Count) ($problem -join "`n")
}

function Assert([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

# Removes a file or folder the check made, if it is there, and warns if it cannot.
function Remove-Made([string] $Path) {
    try { if (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Recurse -Force } }
    catch { Write-Warning "Could not remove $Path, which the check made: $_" }
}

# ErrorAction: Windows PowerShell's Get-FileHash, a module function, ignores the script's ErrorActionPreference when the
# script is run from a prompt, and two missing files would compare equal.
function Get-Hash([string] $Path) { return (Get-FileHash -LiteralPath $Path -ErrorAction Stop).Hash }

function Get-ZipEntries([string] $Zip) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Zip)
    try { return @($archive.Entries | ForEach-Object { $_.FullName }) } finally { $archive.Dispose() }
}

if (Test-Path $key) { throw 'Gatesmith is installed on this machine: uninstall it before checking the setup.' }
# Start-Process and & take a path as a wildcard pattern, and only Windows PowerShell undoes an escaped one: with a [
# or ] in it they would run another file, or none.
foreach ($path in $Artifacts, $temp) {
    Assert ($path -notmatch '[\[\]]') "Cannot check from ${path}: it has [ or ] (the temporary folder: set TMP)."
}
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$folder = Join-Path $temp ('gatesmith-install-' + [guid]::NewGuid().ToString('N'))
$appExe = Join-Path $folder 'Gatesmith.exe'
$cliFolder = Join-Path $folder 'cli'
$cliExe = Join-Path $cliFolder 'gatesmith.exe'
$userPath = Get-UserPath
# Written whole under another name, then moved, which fails where a file is: the saved PATH is never half written,
# and another check's is never replaced.
$saving = "$savedPath.$([guid]::NewGuid().ToString('N'))"
try {
    $userPath | Export-Clixml -LiteralPath $saving
    [IO.File]::Move($saving, $savedPath) # unlike Move-Item, fails where a folder is too
}
catch {
    $cause = $_.Exception.GetBaseException().Message.Trim()
    if (-not (Test-Path -LiteralPath $savedPath)) { throw "Could not save the user's PATH as $savedPath`: $cause" }
    throw ("$savedPath is there ($cause): another check runs, or one ended without putting PATH back, so the " +
        "user's PATH may not be as it was. Once no check runs, put PATH back (if it is a file, Import-Clixml gives " +
        'its Value and Kind) and delete it.')
}
finally { Remove-Made $saving }
$madeData = $false
$marker = Join-Path $data ('gatesmith-check-' + [guid]::NewGuid().ToString('N'))
$unpacked = Join-Path $temp ('gatesmith-zips-' + [guid]::NewGuid().ToString('N'))
$logs = Join-Path $temp ('gatesmith-check-logs-' + [guid]::NewGuid().ToString('N'))
$runs = 0
$lastLog = $null
$passed = $false
try {
    New-Item -ItemType Directory -Path $logs | Out-Null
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

    # Removed afterwards only if this check made it: New-Item fails where the folder came meanwhile.
    if (-not (Test-Path -LiteralPath $data)) {
        New-Item -ItemType Directory -Path $data | Out-Null
        $madeData = $true
        Set-Content -LiteralPath $marker -Value 'The user''s data: uninstalling must keep it.'
    }

    Install-Gatesmith 'addtopath'
    $installed = @(Get-ChildItem -LiteralPath $folder -File -Recurse -Name |
        Where-Object { $_ -notlike 'unins000.*' } | Sort-Object)
    Assert (-not (Compare-Object $expected $installed)) "Installed files differ: $($installed -join ', ')"
    foreach ($file in $expected) {
        $same = (Get-Hash (Join-Path $folder $file)) -eq (Get-Hash (Join-Path $portableApp $file))
        Assert $same "Installed $file differs from the portable zip's"
    }
    $same = (Get-Hash $cliExe) -eq (Get-Hash "$unpacked\cli\gatesmith.exe")
    Assert $same "The CLI zip's gatesmith.exe differs from the installed one"
    $entry = Get-ItemProperty $key
    $appVersion = ((Get-Item -LiteralPath $appExe).VersionInfo.ProductVersion -split '\+')[0]
    Assert ($entry.DisplayName -eq 'Gatesmith') "Uninstall entry named $($entry.DisplayName)"
    Assert ($entry.DisplayVersion -eq $appVersion) "Entry has $($entry.DisplayVersion), the app $appVersion"
    Assert (-not $Version -or $appVersion -eq $Version) "The app is $appVersion, not $Version"
    Assert (Test-Path -LiteralPath $shortcut) 'No Start menu shortcut'
    Assert (Test-CliOnPath) 'The CLI folder is not on PATH'
    & $cliExe --help | Out-Null
    Assert ($LASTEXITCODE -eq 0) "The installed CLI exited with $LASTEXITCODE"
    if ($StartApp) { Test-App }

    # The usual update: no tasks given, so setup keeps the last choice (the task is off by default, so a lost choice
    # would take the folder off), and the folder on PATH, here written in other case with a trailing \.
    $withCli = ((Get-UserPath).Value -split ';' |
        ForEach-Object { if ($_ -eq $cliFolder) { $cliFolder.ToUpperInvariant() + '\' } else { $_ } }) -join ';'
    Set-UserPath @{ Value = $withCli; Kind = 'ExpandString' }
    Install-Gatesmith
    Assert ((Get-UserPath).Value -ceq $withCli) 'An update keeping the task changed PATH'

    Install-Gatesmith ''
    Assert (Test-PathAsBefore) 'An update without the task did not put PATH back as it was'

    if ($SamplePath) {
        Set-UserPath @{ Value = [byte[]](1, 2); Kind = 'Binary' }
        Install-Gatesmith 'addtopath' 20
        Assert ((Get-UserPath).Kind -eq 'Binary') 'Setup changed a PATH it could not read'
        Set-UserPath $pathBefore
    }

    Install-Gatesmith 'addtopath'
    Assert (Test-CliOnPath) 'An update with the task did not add the CLI folder'
    Uninstall-Gatesmith
    Assert (-not (Test-Path -LiteralPath $appExe)) 'Uninstall left the app'
    Assert (-not (Test-Path -LiteralPath $shortcut)) 'Uninstall left the shortcut'
    Assert (Test-PathAsBefore) 'Uninstall did not put PATH back'
    Assert (Test-Path -LiteralPath $(if ($madeData) { $marker } else { $data })) 'Uninstall touched the user data'
    $passed = $true
    "Setup checked ($appVersion): zips, install, files, version, shortcut, PATH, CLI, update, uninstall" +
        $(if ($SamplePath) { ', unreadable PATH' }) + $(if ($StartApp) { ', app.' } else { '; the app not started.' })
}
catch {
    try {
        if (-not $lastLog) { Write-Host 'No setup had run yet.' }
        else { Write-Host "The latest log, $lastLog`:"; Get-Content -LiteralPath $lastLog | Write-Host }
    }
    catch { Write-Host "Could not read $lastLog`: $_" }
    throw
}
finally {
    $made = @($unpacked)
    if ($passed -or -not $runs) { $made += $logs } else { Write-Warning "The setup logs are kept in $logs." }
    if ($madeData) { $made += $data }
    try {
        if (Test-Path $key) { Uninstall-Gatesmith }
        $made += $folder
    }
    catch {
        Write-Warning ("Could not uninstall the checked Gatesmith: its uninstall entry stays, so the next check " +
            "refuses; uninstall it from $folder first. $_")
    }
    try {
        $now = Get-UserPath
        if ($now.Value -cne $userPath.Value -or $now.Kind -ne $userPath.Kind) {
            Set-UserPath $userPath
            Send-EnvironmentChange
            if (-not $SamplePath) { Write-Warning 'PATH was put back as it was before the check.' }
        }
        $made += $savedPath
    }
    catch { Write-Warning "Could not put the user's PATH back ($_): it is saved in $savedPath (Import-Clixml)." }
    foreach ($path in $made) { Remove-Made $path }
}
