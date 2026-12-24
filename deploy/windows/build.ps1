<#
.SYNOPSIS
    Builds ADA-Setup.exe, the Windows installer.

.DESCRIPTION
    Publishes every Windows program with its own copy of .NET, so that the PC it is
    installed on needs nothing first, and packs them with Inno Setup 6. Needs the
    MAUI workload. The phone app is built separately and passed in.

.EXAMPLE
    ./deploy/windows/build.ps1 -PhoneApp ADA.apk -Version 0.1.42
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $PhoneApp,
    [string] $Version = '0.1.0'
)

$ErrorActionPreference = 'Stop'

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$dist = Join-Path $root 'dist'

if (Test-Path $dist) {
    Remove-Item $dist -Recurse -Force
}

function Publish-Program([string] $Project, [string] $Folder, [string[]] $Options) {
    dotnet publish (Join-Path $root $Project) -c Release `
        -o (Join-Path $dist $Folder) "-p:Version=$Version" @Options

    if ($LASTEXITCODE -ne 0) {
        throw "$Project did not build."
    }
}

Publish-Program 'ADA-MKII-UI' 'App' @('-f', 'net10.0-windows10.0.19041.0', '-p:RuntimeIdentifierOverride=win-x64')

$selfContained = '-r', 'win-x64', '--self-contained'
Publish-Program 'ADA-MKII-Server' 'Server' ($selfContained + '-p:HideConsole=true')
Publish-Program 'ADA-MKII-DataManager' 'DataManager' $selfContained
Publish-Program 'ADA-MKII-Companion' 'Companion' $selfContained

New-Item (Join-Path $dist 'Phone') -ItemType Directory | Out-Null
Copy-Item $PhoneApp (Join-Path $dist 'Phone\ADA.apk')

$compiler = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
& $compiler /Qp "/DVersion=$Version" "/DSource=$dist" "/O$root" (Join-Path $PSScriptRoot 'ADA.iss')

if ($LASTEXITCODE -ne 0) {
    throw 'The installer could not be packed.'
}
