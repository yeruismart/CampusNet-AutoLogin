# CampusNet AutoLogin

面向**成都信息工程大学校园网当前锐捷 / H3C ePortal + CAS 认证页**的 Windows 后台自动认证工具：登录 Windows 后静默启动，定时检查联网状态，掉线时自动用保存的账号走网页登录流程并选择**电信**，最后验证公网恢复。

> 非学校、锐捷或运营商官方项目。校园网认证流程可能随后台升级变化；本仓库按编写时的实际流程实现，详见 [docs/PROTOCOL.md](docs/PROTOCOL.md)。

## 功能

- **Windows 登录后自动运行**：在当前用户的“启动”文件夹添加快捷方式，无需管理员权限，也不是 Windows 服务。
- **掉线自动重连**：每 30 秒检查网络；确认离线后自动执行 ePortal → CAS 登录 → 选择电信 → 验证联网。
- **低占用**：单个无窗口 .NET Framework 进程，空闲时大多在休眠；无常驻浏览器、无 PowerShell 守护循环。
- **凭据本机加密**：账号密码经 Windows DPAPI（CurrentUser）加密保存为安装目录的 `credentials.dat`，不写日志、不写注册表、不上传第三方。
- **日志可查**：`campusnet.log` 记录启动、检测掉线、成功/失败和退避，约 2 MB 自动轮转。
- **单实例**：同一 Windows 会话只运行一个守护进程。

## 适用条件

- Windows 10 / 11，Windows PowerShell 5.1，系统自带 .NET Framework 4.x 的 `csc.exe`。
- 能打开该校当前校园网认证页，并可用“用户名密码 → 电信”手动登录。其他学校或其它认证方式不在支持范围。
- 同一时间只允许一台设备在线是校园网策略；本项目不会绕过该限制，也不会在别的设备登录。请只在自己的电脑自动恢复自己的账号会话。
- 安装只需普通用户权限，不改代理、DNS、路由、网卡、防火墙或驱动。

## 快速开始

1. 下载本仓库（`Code → Download ZIP` 解压，或 `git clone`）。无需 Visual Studio、.NET SDK 或 Node.js。
2. 双击 `Install.cmd`。它会：用系统自带的 .NET Framework C# 编译器构建 `dist\CampusNetAutoLogin.exe`；把程序和文档复制到 `%LOCALAPPDATA%\Programs\CampusNetAutoLogin`；弹窗让你输入学号/账号和密码（密码默认隐藏）；用 DPAPI 保存 `credentials.dat`；在“启动”文件夹创建 `CampusNetAutoLogin.lnk`；立即在后台启动。
3. 以后登录 Windows 后自动后台运行，无需手动认证。日志在 `%LOCALAPPDATA%\Programs\CampusNetAutoLogin\campusnet.log`。

也可在 PowerShell 中运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1
```

`Install.cmd` 已用 `-ExecutionPolicy Bypass` 调用脚本。程序是从开源源码构建的未签名可执行文件；请只从本仓库获取，或在审查源码后自行构建。

### 安装脚本可选项

| 参数 | 作用 |
| --- | --- |
| `-InstallDir <目录>` | 自定义每个用户的安装目录，默认 `%LOCALAPPDATA%\Programs\CampusNetAutoLogin`。 |
| `-ResetCredentials` | 重新弹窗录入账号密码；若取消，旧凭据保持不变。 |
| `-NoStartup` | 不创建登录启动快捷方式。 |
| `-NoLaunch` | 安装后不立即启动。 |
| `-SkipBuild` | 使用已有 `dist\CampusNetAutoLogin.exe`，跳过编译。 |
| `-SkipCredentials` | 跳过凭据弹窗（自动化测试/预置凭据时用；没有凭据时程序不会登录）。 |

换密码：在仓库目录运行

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1 -ResetCredentials
```

### 卸载

双击 `Uninstall.cmd`，或运行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Uninstall.ps1`。默认会停掉从该安装目录启动的进程，删除属于它的启动快捷方式，并删除 `%LOCALAPPDATA%\Programs\CampusNetAutoLogin`（含加密凭据和日志）。脚本依靠安装目录中的 `.campusnet-auto-login-install` 标记防误删普通目录。想保留凭据和日志：加 `-KeepData`。

## 它如何工作

1. 每 30 秒向 `http://www.msftconnecttest.com/connecttest.txt` 发起短超时 GET；只有 HTTP 200 且正文包含 `Microsoft Connect Test` 才认为公网在线。认证页劫持返回其他正文会判离线。
2. 判定离线且网卡有连接时：用 UDP connect 发现访问校园门户的本机 IPv4 → 获取新 ePortal session → CAS 页取一次性 AES 密钥和 execution token → 用 AES-128-ECB 加密密码并提交 → 取 ticket 页 → 查询服务列表并选“电信” → 提交 `serviceLogin` → 再取公网连通性测试页确认恢复。
3. 失败按 10、20、40、80、160、300 秒退避后重试，成功后恢复 30 秒轮询。睡眠/休眠唤醒后会重新检测。
4. 请求只直连校园门户（`10.254.241.66`）或微软连通性测试地址，不走代理、不经远程服务器、没有遥测或分析。日志不写入密码、加密后的密码、Cookie 或 ticket。完整请求流程见 [docs/PROTOCOL.md](docs/PROTOCOL.md)。

## 安全与隐私

- **仓库不包含真实账号、密码、DPAPI 密文、Cookie、ticket、运行日志、个人截图或浏览器资料。** `.gitignore` 已忽略凭据、日志、构建产物和临时目录。
- 密码通过 Windows `ProtectedData.Protect` 加密，只有同一台电脑的同一 Windows 用户能解密；换电脑或换用户要重新录入。DPAPI 不能防御同一用户会话下的恶意软件或管理员。
- `credentials.dat` 是私密文件，不要上传或发给别人；若从别处拿到预置凭据也不要使用。请只运行本仓库脚本、输入自己的账号。
- 程序不把明文密码写入磁盘，但运行时需在内存解密并发送给学校 CAS 登录页，这是网页自动登录的必然要求。
- 不改 Wi-Fi、路由、DNS、代理或网卡设置，不绕过认证、限速、终端数限制或校园网规定。

## 已知限制与排错

- **不是“绝对不会掉线”的保活器。** 后台探测会产生少量流量，可能影响空闲判定，但后台策略可能变化，不能保证阻止踢下线。目标是：Windows 已登录、账号密码仍有效时，发现被踢后自动重新认证。编写当天在本机 Windows 11 实测：人为通过门户下线后约 27 秒恢复联网（检测到登录成功约 3 秒）。
- **在 Windows 用户登录后才启动**：这是 Startup 快捷方式，不是系统服务。锁屏/睡眠时已登录用户仍可运行；未登录桌面或冷启动尚未进入 Windows 前不会自动认证。
- 若校园网改成验证码、短信/双因素或换了登录页，日志会记录 `login paused: CAS page is requesting a captcha` 或流程错误并退避；需手动登录或更新本项目。
- 网线未插、Wi-Fi 未连或门户不可达时只能等待/重试。
- 示例日志（pid/时间不同）：

```text
2026-12-31 16:43:56  startup: pid=1234 version=1.0.0
2026-12-31 16:43:57  startup: internet already online
...
2026-12-31 16:44:29  offline detected: trying automatic login
2026-12-31 16:44:32  login success: CAS + telecom (ctcc) + internet verified
```

- 查看日志：`Get-Content -Encoding UTF8 "$env:LOCALAPPDATA\Programs\CampusNetAutoLogin\campusnet.log" -Tail 30`。
- 无窗口、无托盘图标是正常设计；在任务管理器看 `CampusNetAutoLogin.exe` 或查日志。
- 若日志报 `login exception`、`login failed` 或 `CAS POST unexpected HTTP`，先手动打开门户确认账号和认证页正常。**不要**把完整个人日志、密码或 `credentials.dat` 发到 Issue。

### 诊断

`--probe` 只读诊断：在线时执行到 `serviceSelection` 后停止，不调用 `serviceLogin`，不会重新登录或改运营商。它和守护进程共用单实例互斥量，所以先暂停已运行的实例再运行：

```powershell
$exe = "$env:LOCALAPPDATA\Programs\CampusNetAutoLogin\CampusNetAutoLogin.exe"
Start-Process -FilePath $exe -ArgumentList '--probe' -Wait
Get-Content -Encoding UTF8 "$env:LOCALAPPDATA\Programs\CampusNetAutoLogin\campusnet.log" -Tail 8
```

Probe 结束后重新登录 Windows 或运行正常安装流程即可恢复守护。日常使用不需要执行。

## 仓库结构

```text
CampusNetAutoLogin/
├─ src/CampusNetAutoLogin.cs   # 全部守护逻辑（C# 5 / .NET Framework 4.x）
├─ Install.ps1 / Install.cmd   # 用户级安装、凭据设置、启动项、启动
├─ Setup-Credentials.ps1       # WinForms 凭据输入 + DPAPI
├─ Uninstall.ps1 / .cmd        # 卸载
├─ build.ps1 / build.cmd       # 用系统自带 csc 构建 dist\CampusNetAutoLogin.exe
├─ docs/PROTOCOL.md            # 已分析和使用的 HTTP 认证流程
├─ LICENSE                     # MIT
└─ .gitignore
```

仓库内容位于 `CampusNet-AutoLogin` 目录；文档内链接相对该目录。

## 构建与开发

要求 Windows 10/11、Windows PowerShell 5.1、.NET Framework 4.x（系统自带，无联网下载依赖）：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

产物为 `dist\CampusNetAutoLogin.exe`，脚本打印 SHA-256。无包管理器依赖、无第三方 DLL、无原生程序集；修改 `src\CampusNetAutoLogin.cs` 后重新构建即可。安装后的日志与加密凭据在安装目录，不在 `src\`。

### 适配其他门户或学校

本实现依赖“H3C ePortal 工作流 + CAS 用户名密码 + AES 字段 + 选择运营商”的页面结构；其他学校可能完全不同，不保证可用。相近 H3C 门户可 fork 后从 `PortalSession.Portal`、`Program.FlowKey`、CAS 路径、`serviceSelection` 匹配条件和连通性检查地址开始修改，请先在测试环境确认。欢迎通过 Issue/PR 分享通用化改进，勿附真实账号或日志。

## 许可与免责声明

以 [MIT License](LICENSE) 发布。请自行判断并遵守所在学校上网规定，仅用于自动化本人获授权的账号登录；不得用于绕过认证、共享账号、突破终端数限制或其它不当用途。程序按“现状”提供，不附带任何担保。
