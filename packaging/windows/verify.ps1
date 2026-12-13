<#
.SYNOPSIS
Installs, updates and uninstalls the setup package.ps1 made, and checks each step and the two zips.

.DESCRIPTION
Runs the setup silently for the current user into a new temporary folder (never over an installed Gatesmith) and
checks: the files match the portable zip, whose names use /; the CLI zip holds the same CLI and the licence; the
uninstall entry has the app's version (and Version, when given); with StartApp, the app starts and keeps running;
the "add to PATH" task puts the CLI's folder on the user's PATH and an update without it takes it off, the rest of
PATH unchanged; the installed CLI runs; uninstalling removes the app, the shortcut, the entry and the PATH change, and
leaves the user's data folder (on a machine without one, a marker put there) alone. If a check fails, Gatesmith is
uninstalled and the user's PATH put back as it was.

.PARAMETER Artifacts
The folder package.ps1 wrote to. Default: artifacts\ in the repository.

.PARAMETER Version
The version the files must have, as in Directory.Build.props. Default: not checked against one.

.PARAMETER StartApp
Also start the installed app. It connects to a Z-397 that is plugged in and reads the reader behind it, as it always
does, so CI passes this and a check on a desk does not unless asked.
#>
param(
    [string] $Artifacts = (Join-Path $PSScriptRoot '..\..\artifacts'),
    [string] $Version = '',
    [switch] $StartApp
)

$ErrorActionPreference = 'Stop'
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

function Assert([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

function Get-ZipEntries([string] $Zip) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Zip)
    try { return @($archive.Entries | ForEach-Object { $_.FullName }) } finally { $archive.Dispose() }
}

if (Test-Path $key) { throw 'Gatesmith is installed on this machine: uninstall it before checking the setup.' }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$folder = Join-Path ([IO.Path]::GetTempPath()) ('gatesmith-install-' + [guid]::NewGuid().ToString('N'))
$cliFolder = Join-Path $folder 'cli'
$pathBefore = Get-UserPath
$hadData = Test-Path $data
$marker = Join-Path $data ('gatesmith-check-' + [guid]::NewGuid().ToString('N'))
$unpacked = Join-Path ([IO.Path]::GetTempPath()) ('gatesmith-zips-' + [guid]::NewGuid().ToString('N'))
try {
    $portableZip = Join-Path $Artifacts 'gatesmith-win-x64.zip'
    $cliZip = Join-Path $Artifacts 'gatesmith-cli-win-x64.zip'
    foreach ($zip in $portableZip, $cliZip) {
        $named = @(Get-ZipEntries $zip | Where-Object { $_ -like '*\*' })
        Assert (-not $named.Count) "$zip names entries with \: $($named -join ', ')"
    }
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

    if ($StartApp) {
        $app = Start-Process (Join-Path $folder 'Gatesmith.exe') -PassThru
        Start-Sleep -Seconds 8
        $running = -not $app.HasExited
        if ($running) { Stop-Process -Id $app.Id -Force; $app.WaitForExit() }
        Assert $running "The app exited at once with $($app.ExitCode)"
    }

    Install-Gatesmith ''
    $after = Get-UserPath
    Assert ($after.Value -eq $pathBefore.Value -and $after.Kind -eq $pathBefore.Kind) `
        'An update without the task did not put PATH back as it was'

    Install-Gatesmith 'addtopath'
    Uninstall-Gatesmith
    Assert (-not (Test-Path (Join-Path $folder 'Gatesmith.exe'))) 'Uninstall left the app'
    Assert (-not (Test-Path $shortcut)) 'Uninstall left the shortcut'
    $after = Get-UserPath
    Assert ($after.Value -eq $pathBefore.Value -and $after.Kind -eq $pathBefore.Kind) 'Uninstall did not put PATH back'
    Assert ((Test-Path $data) -and ($hadData -or (Test-Path $marker))) 'Uninstall touched the user data folder'
    'Setup checked: zips, install, files, version, app, shortcut, PATH, CLI, update, uninstall.'
}
finally {
    try { if (Test-Path $key) { Uninstall-Gatesmith } }
    catch { Write-Warning "Could not uninstall the checked Gatesmith: $_" }
    $now = Get-UserPath
    if ($now.Value -ne $pathBefore.Value -or $now.Kind -ne $pathBefore.Kind) {
        if ($null -eq $pathBefore.Value) { Remove-ItemProperty 'HKCU:\Environment' -Name Path }
        else { Set-ItemProperty 'HKCU:\Environment' -Name Path -Value $pathBefore.Value -Type $pathBefore.Kind }
        Write-Warning 'PATH was put back as it was before the check.'
    }
    if (-not $hadData) { Remove-Item -LiteralPath $data -Recurse -Force -ErrorAction SilentlyContinue }
    Remove-Item -LiteralPath $unpacked, $folder -Recurse -Force -ErrorAction SilentlyContinue
}
