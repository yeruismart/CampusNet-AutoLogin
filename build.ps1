#requires -Version 5.1
<#
.SYNOPSIS
    Build CampusNetAutoLogin.exe with the C# compiler that ships with Windows/.NET Framework.
.DESCRIPTION
    No Visual Studio, .NET SDK or package download is required.
#>
[CmdletBinding()]
param(
    [string]$OutputDir = ''
)

$ErrorActionPreference = 'Stop'

# $PSScriptRoot is not available while Windows PowerShell 5.1 evaluates param defaults.
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $PSScriptRoot 'dist'
}

$sourceFiles = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File | Sort-Object Name | ForEach-Object { $_.FullName })
if ($sourceFiles.Count -eq 0) {
    throw 'No C# source files found in the src directory.'
}

$iconPath = Join-Path $PSScriptRoot 'assets\app.ico'
if (-not (Test-Path -LiteralPath $iconPath -PathType Leaf)) {
    throw 'Missing assets\app.ico. Restore the bundled icon asset before building.'
}

$frameworkRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $frameworkRoot 'csc.exe'))) {
    $frameworkRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$csc = Join-Path $frameworkRoot 'csc.exe'
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
    throw 'Cannot find the .NET Framework 4.x C# compiler (csc.exe). Windows 10/11 with .NET Framework 4.x is required.'
}

if (-not [System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir = Join-Path (Get-Location).Path $OutputDir
}
$OutputDir = [System.IO.Path]::GetFullPath($OutputDir)
if (-not (Test-Path -LiteralPath $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
}

$outExe = Join-Path $OutputDir 'CampusNetAutoLogin.exe'
$tempExe = Join-Path ([System.IO.Path]::GetTempPath()) ('CampusNetAutoLogin.build.' + [guid]::NewGuid().ToString('N') + '.exe')
$arguments = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    ('/win32icon:' + $iconPath),
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Web.Extensions.dll',
    '/r:System.Security.dll',
    '/r:System.IO.Compression.dll',
    '/r:System.IO.Compression.FileSystem.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.Drawing.dll',
    ('/out:' + $tempExe)
)
$arguments += $sourceFiles

Write-Host 'Building CampusNetAutoLogin.exe ...'
& $csc @arguments
if ($LASTEXITCODE -ne 0) {
    Remove-Item -LiteralPath $tempExe -Force -ErrorAction SilentlyContinue
    throw "C# compilation failed with exit code $LASTEXITCODE"
}

try {
    Move-Item -LiteralPath $tempExe -Destination $outExe -Force
} catch {
    Remove-Item -LiteralPath $tempExe -Force -ErrorAction SilentlyContinue
    throw ("Could not write $outExe. Close any running CampusNetAutoLogin.exe from this build folder and retry. " + $_.Exception.Message)
}

$item = Get-Item -LiteralPath $outExe
$hash = (Get-FileHash -LiteralPath $outExe -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host ('Built: ' + $outExe)
Write-Host ('Size: ' + $item.Length + ' bytes')
Write-Host ('SHA256: ' + $hash)
