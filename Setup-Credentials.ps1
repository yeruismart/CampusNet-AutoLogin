#requires -Version 5.1
<#
.SYNOPSIS
    Ask for the campus account and save it as a DPAPI-protected credentials.dat.
.PARAMETER CredentialPath
    Target file. Install.ps1 passes the credentials file in its install directory.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$CredentialPath
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Security

$CredentialPath = [System.IO.Path]::GetFullPath($CredentialPath)
$parent = Split-Path -Parent $CredentialPath
if (-not (Test-Path -LiteralPath $parent -PathType Container)) {
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
}

$form = New-Object System.Windows.Forms.Form
$form.Text = '校园网自动登录 - 账号设置'
$form.ClientSize = New-Object System.Drawing.Size(480, 285)
$form.StartPosition = 'CenterScreen'
$form.FormBorderStyle = 'FixedDialog'
$form.MaximizeBox = $false
$form.MinimizeBox = $false
$form.TopMost = $true
$form.Font = New-Object System.Drawing.Font('Microsoft YaHei UI', 10)

$title = New-Object System.Windows.Forms.Label
$title.Text = '请输入你的校园网账号和密码'
$title.AutoSize = $true
$title.Location = New-Object System.Drawing.Point(28, 20)
$form.Controls.Add($title)

$lblUser = New-Object System.Windows.Forms.Label
$lblUser.Text = '账号（学号 / 用户名）'
$lblUser.AutoSize = $true
$lblUser.Location = New-Object System.Drawing.Point(28, 62)
$form.Controls.Add($lblUser)

$tbUser = New-Object System.Windows.Forms.TextBox
$tbUser.Location = New-Object System.Drawing.Point(28, 86)
$tbUser.Size = New-Object System.Drawing.Size(420, 28)
$form.Controls.Add($tbUser)

$lblPass = New-Object System.Windows.Forms.Label
$lblPass.Text = '密码'
$lblPass.AutoSize = $true
$lblPass.Location = New-Object System.Drawing.Point(28, 122)
$form.Controls.Add($lblPass)

$tbPass = New-Object System.Windows.Forms.TextBox
$tbPass.Location = New-Object System.Drawing.Point(28, 146)
$tbPass.Size = New-Object System.Drawing.Size(420, 28)
$tbPass.UseSystemPasswordChar = $true
$form.Controls.Add($tbPass)

$chkShow = New-Object System.Windows.Forms.CheckBox
$chkShow.Text = '显示密码'
$chkShow.AutoSize = $true
$chkShow.Location = New-Object System.Drawing.Point(28, 180)
$form.Controls.Add($chkShow)
$chkShow.Add_CheckedChanged({ $tbPass.UseSystemPasswordChar = -not $chkShow.Checked })

$note = New-Object System.Windows.Forms.Label
$note.Text = '密码只保存在本机，由 Windows DPAPI（当前用户）加密，不会上传到网络。'
$note.AutoSize = $false
$note.Size = New-Object System.Drawing.Size(420, 24)
$note.Location = New-Object System.Drawing.Point(28, 208)
$note.ForeColor = [System.Drawing.Color]::DimGray
$form.Controls.Add($note)

$ok = New-Object System.Windows.Forms.Button
$ok.Text = '保存并继续'
$ok.Size = New-Object System.Drawing.Size(130, 32)
$ok.Location = New-Object System.Drawing.Point(222, 240)
$form.Controls.Add($ok)

$cancel = New-Object System.Windows.Forms.Button
$cancel.Text = '取消'
$cancel.Size = New-Object System.Drawing.Size(80, 32)
$cancel.Location = New-Object System.Drawing.Point(368, 240)
$form.Controls.Add($cancel)
$cancel.Add_Click({ $form.Close() })

$script:saved = $false
$ok.Add_Click({
    try {
        $u = $tbUser.Text.Trim()
        $p = $tbPass.Text
        if ([string]::IsNullOrWhiteSpace($u) -or [string]::IsNullOrEmpty($p)) {
            [System.Windows.Forms.MessageBox]::Show($form, '账号和密码都不能为空。', '校园网自动登录') | Out-Null
            return
        }
        $payload = @{ username = $u; password = $p } | ConvertTo-Json -Compress
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($payload)
        $blob = [System.Security.Cryptography.ProtectedData]::Protect($bytes, $null, [System.Security.Cryptography.DataProtectionScope]::CurrentUser)
        $tempPath = $CredentialPath + '.tmp'
        [System.IO.File]::WriteAllBytes($tempPath, $blob)
        if (Test-Path -LiteralPath $CredentialPath) {
            Remove-Item -LiteralPath $CredentialPath -Force
        }
        Move-Item -LiteralPath $tempPath -Destination $CredentialPath
        $script:saved = $true
        $form.Close()
    } catch {
        [System.Windows.Forms.MessageBox]::Show($form, ('保存失败: ' + $_.Exception.Message), '校园网自动登录') | Out-Null
    }
})

$form.AcceptButton = $ok
$form.CancelButton = $cancel
[void]$form.ShowDialog()

if ($script:saved) {
    $length = (Get-Item -LiteralPath $CredentialPath).Length
    Write-Output ('Saved DPAPI-protected credentials (' + $length + ' bytes): ' + $CredentialPath)
    exit 0
}
Write-Output 'Credential setup cancelled.'
exit 2
