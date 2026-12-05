# Build and package a ready-to-run zip: XiaoYaOpt.exe + skill timing table + short README.
# Usage: powershell -ExecutionPolicy Bypass -File .\release.ps1 -Version 1.0.0
# Keep this file ASCII-only (Windows PowerShell 5.1 reads scripts in the ANSI code page).
#
# The exe is compiled straight into the staging folder (not bin\), so packaging works even while
# XiaoYaOpt is running from bin\. The zip carries docs\README-release.md as README.md; the full
# illustrated guide stays on GitHub.
param([Parameter(Mandatory = $true)][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }

$dist = Join-Path $root 'dist'
$stage = Join-Path $dist "XiaoYaOpt-$Version"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

# Same compiler options as build.ps1
$exe = Join-Path $stage 'XiaoYaOpt.exe'
$sources = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$refs = '/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Xml.dll'
$iconArgs = @()
$ico = Join-Path $root 'assets\app.ico'
if (Test-Path $ico) { $iconArgs = @("/win32icon:$ico") }
& $csc /nologo /target:winexe /optimize+ /codepage:65001 "/out:$exe" $iconArgs $refs $sources | Where-Object { $_ -notmatch 'warning CS' }
if ($LASTEXITCODE -ne 0) { throw "Build failed (exit $LASTEXITCODE)" }

Copy-Item (Join-Path $root 'data\*.csv') $stage
Copy-Item (Join-Path $root 'docs\README-release.md') (Join-Path $stage 'README.md')

$zip = Join-Path $dist "XiaoYaOpt-$Version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Write-Host "Packaged: $zip"
Get-ChildItem $stage | ForEach-Object { Write-Host ("  " + $_.Name + "  " + $_.Length) }
