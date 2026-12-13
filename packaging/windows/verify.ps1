<#
.SYNOPSIS
Installs, updates and uninstalls the setup package.ps1 made, and checks each step.

.DESCRIPTION
Runs the setup silently for the current user into a new temporary folder (never over an installed Gatesmith) and
checks: the files match the portable zip; the uninstall entry has the version; the "add to PATH" task puts the CLI's
folder on the user's PATH and an update without it takes it off; the installed CLI runs; uninstalling removes the
files, the shortcut, the entry and the PATH change, and leaves the user's data folder alone. The user's PATH is put
back as it was if a check fails.

.PARAMETER Artifacts
The folder package.ps1 wrote to. Default: artifacts\ in the repository.
#>
param([string] $Artifacts = (Join-Path $PSScriptRoot '..\..\artifacts'))

$ErrorActionPreference = 'Stop'
$Artifacts = (Resolve-Path $Artifacts).Path
$setup = Join-Path $Artifacts 'gatesmith-win-x64-setup.exe'
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{4576C031-A443-4C8C-8BD7-640CDD1AAA99}_is1'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Gatesmith.lnk'
$data = Join-Path $env:LOCALAPPDATA 'Gatesmith'

function Get-UserPath { (Get-ItemProperty 'HKCU:\Environment' -Name Path -ErrorAction SilentlyContinue).Path }

function Install-Gatesmith([string] $Tasks) {
    $process = Start-Process $setup -Wait -PassThru -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES',
        '/NORESTART', "/DIR=`"$folder`"", "/TASKS=`"$Tasks`"")
    if ($process.ExitCode -ne 0) { throw "Setup exited with $($process.ExitCode)" }
}

function Assert([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

if (Test-Path $key) { throw 'Gatesmith is installed on this machine: uninstall it before checking the setup.' }
$folder = Join-Path ([IO.Path]::GetTempPath()) ('gatesmith-install-' + [guid]::NewGuid().ToString('N'))
$cliFolder = Join-Path $folder 'cli'
$pathBefore = Get-UserPath
$hadData = Test-Path $data
$portable = Join-Path ([IO.Path]::GetTempPath()) ('gatesmith-portable-' + [guid]::NewGuid().ToString('N'))
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $Artifacts 'gatesmith-win-x64.zip'), $portable)
    $portableApp = Join-Path $portable 'Gatesmith'
    $expected = @(Get-ChildItem -LiteralPath $portableApp -File -Recurse -Name | Sort-Object)

    Install-Gatesmith 'addtopath'
    $installed = @(Get-ChildItem -LiteralPath $folder -File -Recurse -Name |
        Where-Object { $_ -notlike 'unins000.*' } | Sort-Object)
    Assert (-not (Compare-Object $expected $installed)) "Installed files differ: $($installed -join ', ')"
    foreach ($file in $expected) {
        $same = (Get-FileHash (Join-Path $folder $file)).Hash -eq (Get-FileHash (Join-Path $portableApp $file)).Hash
        Assert $same "Installed $file differs from the portable zip's"
    }
    $entry = Get-ItemProperty $key
    $version = (Get-Item (Join-Path $folder 'Gatesmith.exe')).VersionInfo.ProductVersion
    Assert ($entry.DisplayName -eq 'Gatesmith') "Uninstall entry named $($entry.DisplayName)"
    Assert ($version -like "$($entry.DisplayVersion)*") "Entry has $($entry.DisplayVersion), the app $version"
    Assert (Test-Path $shortcut) 'No Start menu shortcut'
    Assert ((Get-UserPath) -split ';' -contains $cliFolder) 'The CLI folder is not on PATH'
    & (Join-Path $cliFolder 'gatesmith.exe') --help | Out-Null
    Assert ($LASTEXITCODE -eq 0) "The installed CLI exited with $LASTEXITCODE"

    Install-Gatesmith ''
    Assert (-not ((Get-UserPath) -split ';' -contains $cliFolder)) 'An update without the task left the CLI on PATH'
    Assert ((Get-UserPath) -eq $pathBefore) 'An update without the task changed PATH'

    Install-Gatesmith 'addtopath'
    $uninstall = Start-Process (Join-Path $folder 'unins000.exe') -Wait -PassThru -ArgumentList @('/VERYSILENT',
        '/SUPPRESSMSGBOXES', '/NORESTART')
    Assert ($uninstall.ExitCode -eq 0) "Uninstall exited with $($uninstall.ExitCode)"
    # The uninstaller finishes from a copy of itself in the temporary folder.
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while ((Test-Path $key) -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 250 }
    Assert (-not (Test-Path $key)) 'Uninstall left its entry'
    Assert (-not (Test-Path (Join-Path $folder 'Gatesmith.exe'))) 'Uninstall left the app'
    Assert (-not (Test-Path $shortcut)) 'Uninstall left the shortcut'
    Assert ((Get-UserPath) -eq $pathBefore) 'Uninstall did not put PATH back'
    Assert ((Test-Path $data) -eq $hadData) 'The user data folder changed'
    'Setup checked: install, files, entry, shortcut, PATH, CLI, update, uninstall.'
}
finally {
    if ((Get-UserPath) -ne $pathBefore) {
        if ($null -eq $pathBefore) { Remove-ItemProperty 'HKCU:\Environment' -Name Path }
        else { Set-ItemProperty 'HKCU:\Environment' -Name Path -Value $pathBefore -Type ExpandString }
        Write-Warning 'PATH was put back as it was before the check.'
    }
    if (Test-Path $key) {
        Start-Process (Join-Path $folder 'unins000.exe') -Wait -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES'
    }
    Remove-Item -LiteralPath $portable, $folder -Recurse -Force -ErrorAction SilentlyContinue
}
