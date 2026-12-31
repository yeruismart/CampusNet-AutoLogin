#requires -Version 5.1
<#
.SYNOPSIS
    Build, install, configure and start CampusNetAutoLogin without administrator rights.

.DESCRIPTION
    Copies the executable into a per-user directory, stores the campus password with
    Windows DPAPI, creates a shortcut in the user's Startup folder, and starts the helper.
    Default install directory: %LOCALAPPDATA%\Programs\CampusNetAutoLogin
#>
[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\CampusNetAutoLogin'),
    [switch]$ResetCredentials,
    [switch]$NoStartup,
    [switch]$NoLaunch,
    [switch]$SkipBuild,
    [switch]$SkipCredentials
)

$ErrorActionPreference = 'Stop'
$appVersion = '1.0.0'

if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    throw 'InstallDir 不能为空。'
}
if (-not [System.IO.Path]::IsPathRooted($InstallDir)) {
    $InstallDir = Join-Path (Get-Location).Path $InstallDir
}
$InstallDir = [System.IO.Path]::GetFullPath($InstallDir).TrimEnd('\')
$pathRoot = [System.IO.Path]::GetPathRoot($InstallDir).TrimEnd('\')
if ([string]::IsNullOrEmpty($InstallDir) -or $InstallDir -ieq $pathRoot) {
    throw "拒绝使用磁盘根目录作为安装目录: $InstallDir"
}

if (-not (Test-Path -LiteralPath $InstallDir -PathType Container)) {
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    Write-Host ('创建安装目录: ' + $InstallDir)
}

$distExe = Join-Path $PSScriptRoot 'dist\CampusNetAutoLogin.exe'
if (-not $SkipBuild) {
    & (Join-Path $PSScriptRoot 'build.ps1')
} elseif (-not (Test-Path -LiteralPath $distExe -PathType Leaf)) {
    throw '-SkipBuild 已指定，但找不到 dist\CampusNetAutoLogin.exe。请先运行 build.ps1，或去掉 -SkipBuild。'
}
if (-not (Test-Path -LiteralPath $distExe -PathType Leaf)) {
    throw "编译产物不存在: $distExe"
}

$exePath = Join-Path $InstallDir 'CampusNetAutoLogin.exe'

# On an upgrade, stop only an instance running from this install directory.
$existing = @(Get-Process -Name 'CampusNetAutoLogin' -ErrorAction SilentlyContinue)
foreach ($proc in $existing) {
    if ($null -eq $proc) { continue }
    $samePath = $false
    try { $samePath = ($proc.Path -ieq $exePath) } catch { }
    if ($samePath) {
        Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
        Write-Host ('停止旧实例: PID ' + $proc.Id)
    }
}
Start-Sleep -Milliseconds 400

Copy-Item -LiteralPath $distExe -Destination $exePath -Force
foreach ($docName in @('README.md', 'LICENSE')) {
    $docPath = Join-Path $PSScriptRoot $docName
    if (Test-Path -LiteralPath $docPath -PathType Leaf) {
        Copy-Item -LiteralPath $docPath -Destination (Join-Path $InstallDir $docName) -Force
    }
}
$marker = Join-Path $InstallDir '.campusnet-auto-login-install'
Set-Content -LiteralPath $marker -Value ('CampusNetAutoLogin ' + $appVersion) -Encoding Ascii

$credPath = Join-Path $InstallDir 'credentials.dat'
$needCredentialSetup = $ResetCredentials -or (-not (Test-Path -LiteralPath $credPath -PathType Leaf))
if ($needCredentialSetup) {
    if ($SkipCredentials) {
        Write-Host '已跳过凭据录入（-SkipCredentials）。首次实际运行前仍需设置账号密码。' -ForegroundColor Yellow
    } else {
        $setupScript = Join-Path $PSScriptRoot 'Setup-Credentials.ps1'
        Write-Host '请在弹窗中输入校园网账号和密码...'
        & powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File $setupScript -CredentialPath $credPath
        $setupExit = $LASTEXITCODE
        if ($setupExit -ne 0) {
            throw '未保存凭据，已取消安装后续步骤。程序文件已复制，但启动项未注册，守护进程也未启动。'
        }
    }
} else {
    Write-Host ('沿用已有凭据: ' + $credPath)
    Write-Host '如需更换账号密码，请加 -ResetCredentials 重新运行 Install.ps1。'
}

if (-not $NoStartup) {
    $startupDir = [Environment]::GetFolderPath('Startup')
    if ([string]::IsNullOrEmpty($startupDir)) {
        throw '无法定位当前用户的 Startup 文件夹。'
    }
    if (-not (Test-Path -LiteralPath $startupDir -PathType Container)) {
        New-Item -ItemType Directory -Path $startupDir -Force | Out-Null
    }
    $shortcutPath = Join-Path $startupDir 'CampusNetAutoLogin.lnk'
    $wsh = New-Object -ComObject WScript.Shell
    $shortcut = $wsh.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = $exePath
    $shortcut.WorkingDirectory = $InstallDir
    $shortcut.WindowStyle = 7
    $shortcut.Description = 'CampusNet AutoLogin - silent campus network sign-in'
    $shortcut.IconLocation = ($exePath + ',0')
    $shortcut.Save()
    if (-not (Test-Path -LiteralPath $shortcutPath -PathType Leaf)) {
        throw ('创建启动快捷方式失败: ' + $shortcutPath)
    }
    Write-Host ('已设置登录后自动启动: ' + $shortcutPath)
} else {
    Write-Host '已按参数跳过启动项设置（-NoStartup）。'
}

if (-not $NoLaunch) {
    Start-Process -FilePath $exePath -WorkingDirectory $InstallDir | Out-Null
    Start-Sleep -Milliseconds 1200
    Write-Host '已启动 CampusNetAutoLogin（无窗口后台运行）。'
} else {
    Write-Host '已按参数暂不启动程序（-NoLaunch）。'
}

Write-Host ''
Write-Host '安装完成。'
Write-Host ('程序目录: ' + $InstallDir)
Write-Host ('运行日志: ' + (Join-Path $InstallDir 'campusnet.log'))
Write-Host '提示: 日志可能包含账号相关错误信息，请勿上传到公开仓库。'
