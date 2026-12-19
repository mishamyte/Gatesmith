<#
.SYNOPSIS
Builds the Windows release files: gatesmith-win-x64-setup.exe, gatesmith-win-x64.zip and gatesmith-cli-win-x64.zip.

.DESCRIPTION
Publishes the app and the CLI as native code (win-x64) and lays them out as installed: the CLI in cli\, since one
folder cannot hold both Gatesmith.exe and gatesmith.exe on Windows. The portable zip holds that folder; the setup
(Inno Setup 6) installs it; the CLI zip holds the CLI alone. Debug symbols and documentation files stay out. Runs in
Windows PowerShell 5.1 and PowerShell 7.

.PARAMETER Output
The folder the three files go to (made if missing). Default: artifacts\ in the repository.

.PARAMETER Iscc
Inno Setup's compiler. Default: ISCC.exe on PATH, else where Inno Setup installs itself for all users or one.
#>
param(
    [string] $Output = (Join-Path $PSScriptRoot '..\..\artifacts'),
    [string] $Iscc = ''
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path

function Invoke-Tool([string] $File, [string[]] $Arguments) {
    & $File @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$File exited with $LASTEXITCODE" }
}

# The files a publish ships, by name. Anything else new (a native library, a data file) stops the build, to be added
# here once it is known to belong.
function Get-Shipped([string] $Folder, [string[]] $Expected) {
    $files = @(Get-ChildItem -LiteralPath $Folder -File -Recurse -Name |
        Where-Object { [IO.Path]::GetExtension($_) -notin '.pdb', '.xml' })
    $unexpected = @($files | Where-Object { $_ -notin $Expected })
    $missing = @($Expected | Where-Object { $_ -notin $files })
    if ($unexpected.Count -or $missing.Count) {
        throw "Publish of $Folder changed. Unexpected: $($unexpected -join ', '). Missing: $($missing -join ', ')."
    }
    return $files
}

# A zip of a folder's files, named with / as the zip format requires (Windows PowerShell's ZipFile writes \), each
# under Prefix.
function New-Zip([string] $Folder, [string] $Zip, [string] $Prefix) {
    Remove-Item -LiteralPath $Zip -ErrorAction SilentlyContinue
    $archive = [IO.Compression.ZipFile]::Open($Zip, 'Create')
    try {
        foreach ($file in Get-ChildItem -LiteralPath $Folder -File -Recurse -Name) {
            $entry = $Prefix + ($file -replace '\\', '/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $Folder $file), $entry,
                'Optimal') | Out-Null
        }
    }
    finally { $archive.Dispose() }
}

if (-not $Iscc) {
    $Iscc = @((Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source,
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
        Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
    if (-not $Iscc) { throw 'Inno Setup 6 not found: install it, or pass -Iscc.' }
}
# & takes a path as a wildcard pattern: with a [ or ] in it, it would run another file, or none.
if ($Iscc -match '[\[\]]') { throw "Cannot run $Iscc, which has [ or ]: pass -Iscc a path without them." }

# MinVer's version, from the git tags (Directory.Build.props), which it sets as the build runs.
$version = (& dotnet msbuild (Join-Path $root 'src\Gatesmith.Cli\Gatesmith.Cli.csproj') -restore -t:MinVer `
    -getProperty:Version).Trim()
if ($LASTEXITCODE -ne 0 -or -not $version) { throw 'Could not read the version.' }
# Windows file versions are numbers only: 1.0.0-beta.1 is 1.0.0 there.
$numeric = ($version -split '-')[0]

New-Item -ItemType Directory -Force -Path $Output | Out-Null
$Output = (Resolve-Path -LiteralPath $Output).Path
$stage = Join-Path ([IO.Path]::GetTempPath()) ('gatesmith-package-' + [guid]::NewGuid().ToString('N'))
try {
    Invoke-Tool dotnet @('publish', (Join-Path $root 'src\Gatesmith.Desktop'), '-c', 'Release', '-r', 'win-x64',
        '-o', "$stage\desktop")
    Invoke-Tool dotnet @('publish', (Join-Path $root 'src\Gatesmith.Cli'), '-c', 'Release', '-r', 'win-x64',
        '-o', "$stage\cli")

    $app = Join-Path $stage 'Gatesmith'
    New-Item -ItemType Directory -Force -Path "$app\cli" | Out-Null
    $desktop = Get-Shipped "$stage\desktop" @('Gatesmith.exe', 'av_libglesv2.dll', 'libHarfBuzzSharp.dll',
        'libSkiaSharp.dll')
    foreach ($file in $desktop) { Copy-Item -LiteralPath "$stage\desktop\$file" -Destination $app }
    Get-Shipped "$stage\cli" @('gatesmith.exe') | Out-Null
    Copy-Item -LiteralPath "$stage\cli\gatesmith.exe" -Destination "$app\cli"
    Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination "$app\LICENSE.txt"

    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    New-Zip $app (Join-Path $Output 'gatesmith-win-x64.zip') 'Gatesmith/'

    $cli = Join-Path $stage 'cli-zip'
    New-Item -ItemType Directory -Force -Path $cli | Out-Null
    Copy-Item -LiteralPath "$app\cli\gatesmith.exe", "$app\LICENSE.txt" -Destination $cli
    New-Zip $cli (Join-Path $Output 'gatesmith-cli-win-x64.zip') ''

    Invoke-Tool $Iscc @('/Q', "/DAppVersion=$version", "/DNumericVersion=$numeric", "/DSource=$app",
        "/DRoot=$root", "/DOutputDir=$Output", (Join-Path $PSScriptRoot 'gatesmith.iss'))

    Get-ChildItem -LiteralPath $Output -Filter 'gatesmith-*win-x64*' |
        ForEach-Object { '{0,-32} {1,6:N1} MB' -f $_.Name, ($_.Length / 1MB) }
}
finally {
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}
