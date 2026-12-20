<#
.SYNOPSIS
    Build the Nexus v1.0.0 release: self-contained publish + Inno Setup installer.

.DESCRIPTION
    Publishes Nexus for win-x64 (self-contained, no .NET runtime needed by users),
    then compiles installer\Nexus.iss into dist\NexusSetup-1.0.0.exe.
    Requires the .NET 8 SDK and Inno Setup 6 (ISCC.exe on PATH or in a standard
    install location).

.EXAMPLE
    .\build-release.ps1
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

Get-Process Nexus -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

Write-Host '== Publishing (self-contained, win-x64) =='
Remove-Item -Recurse -Force publish -ErrorAction SilentlyContinue
dotnet publish Nexus.csproj -c Release -r win-x64 --self-contained true -o publish
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

# WebView2 browser data created next to the exe during testing must not ship.
Remove-Item -Recurse -Force 'publish\Nexus.exe.WebView2' -ErrorAction SilentlyContinue

Write-Host '== Building installer =='
$iscc = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source,
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 6\ISCC.exe'
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw 'ISCC.exe not found. Install Inno Setup 6: winget install JRSoftware.InnoSetup' }

& $iscc 'installer\Nexus.iss'
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compile failed' }

Write-Host "Done: $root\dist\NexusSetup-1.0.0.exe"
