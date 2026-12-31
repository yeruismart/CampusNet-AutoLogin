#requires -Version 5.1
<#
.SYNOPSIS
    Stop the helper and remove its Startup shortcut and per-user install directory.

.PARAMETER KeepData
    Remove the executable and documentation but keep credentials.dat and logs.
#>
[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\CampusNetAutoLogin'),
    [switch]$KeepData
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    throw 'InstallDir 不能为空。'
}
if (-not [System.IO.Path]::IsPathRooted($InstallDir)) {
    $InstallDir = Join-Path (Get-Location).Path $InstallDir
}
$InstallDir = [System.IO.Path]::GetFullPath($InstallDir).TrimEnd('\')
$pathRoot = [System.IO.Path]::GetPathRoot($InstallDir).TrimEnd('\')
if ([string]::IsNullOrEmpty($InstallDir) -or $InstallDir -ieq $pathRoot) {
    throw "拒绝操作磁盘根目录: $InstallDir"
}
$exePath = Join-Path $InstallDir 'CampusNetAutoLogin.exe'
$marker = Join-Path $InstallDir '.campusnet-auto-login-install'

if (Test-Path -LiteralPath $InstallDir -PathType Container) {
    if (-not $KeepData -and -not (Test-Path -LiteralPath $marker -PathType Leaf)) {
        throw "安全保护: $InstallDir 中没有 .campusnet-auto-login-install 标记，拒绝递归删除。请确认 InstallDir 是否填写正确。"
    }
}

# Remove only our own Startup shortcut (check its target first).
$startupDir = [Environment]::GetFolderPath('Startup')
if (-not [string]::IsNullOrEmpty($startupDir)) {
    $shortcutPath = Join-Path $startupDir 'CampusNetAutoLogin.lnk'
    if (Test-Path -LiteralPath $shortcutPath -PathType Leaf) {
        $wsh = New-Object -ComObject WScript.Shell
        $shortcut = $wsh.CreateShortcut($shortcutPath)
        if ($shortcut.TargetPath -ieq $exePath) {
            Remove-Item -LiteralPath $shortcutPath -Force
            Write-Host ('已删除启动快捷方式: ' + $shortcutPath)
        } else {
            Write-Host ('启动快捷方式指向其他位置，已保留: ' + $shortcut.TargetPath) -ForegroundColor Yellow
        }
    }
}

# Stop only processes launched from this install directory.
$procs = @(Get-Process -Name 'CampusNetAutoLogin' -ErrorAction SilentlyContinue)
foreach ($proc in $procs) {
    if ($null -eq $proc) { continue }
    $samePath = $false
    try { $samePath = ($proc.Path -ieq $exePath) } catch { }
    if ($samePath) {
        Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
        Write-Host ('已停止后台进程: PID ' + $proc.Id)
    }
}
if ($procs.Count -gt 0) { Start-Sleep -Milliseconds 500 }

if (-not (Test-Path -LiteralPath $InstallDir -PathType Container)) {
    Write-Host '安装目录已不存在，无需继续清理。'
    exit 0
}

if ($KeepData) {
    foreach ($name in @('CampusNetAutoLogin.exe', 'README.md', 'LICENSE')) {
        $item = Join-Path $InstallDir $name
        if (Test-Path -LiteralPath $item -PathType Leaf) {
            Remove-Item -LiteralPath $item -Force
        }
    }
    Write-Host '已删除程序文件和文档，保留了凭据与日志:'
    Write-Host ('  ' + $InstallDir)
} else {
    Remove-Item -LiteralPath $InstallDir -Recurse -Force
    Write-Host ('已删除安装目录: ' + $InstallDir)
}
Write-Host '卸载完成。'
