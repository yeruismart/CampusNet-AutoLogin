# CampusNet AutoLogin v1.1.0

面向**成都信息工程大学校园网当前锐捷 ePortal + CAS 认证页**的 Windows 后台自动认证工具。一个 EXE 完成首次设置，保存账号密码和运营商后，登录 Windows 时静默恢复认证，掉线时自动重连。

> 非学校、锐捷或运营商官方项目。门户可能更新，已验证流程见 [docs/PROTOCOL.md](docs/PROTOCOL.md)。

## 功能

- **单文件 EXE，首次打开就是设置向导**：填写校园网账号和密码，读取门户当前实际提供的运营商列表，选中自己的运营商后保存。
- **保存前测试登录**：点击“保存并登录”后真实提交所选运营商并验证联网，成功才保存本机设置。
- **开机自动认证**：首次设置默认勾选“登录 Windows 后自动启动”，在当前用户 Startup 文件夹创建快捷方式，以 `--daemon` 在后台静默运行。不需要管理员权限，不是系统服务。
- **掉线自动重连**：守护每 30 秒做一次小流量连通性检查；确认离线时用已保存的运营商重新登录，再确认公网恢复。
- **低占用**：单个无窗口 .NET Framework 进程，空闲时主要休眠；不用浏览器或 PowerShell 循环。
- **凭据保护**：账号和密码用 Windows DPAPI（CurrentUser）加密，只有本机同一个 Windows 用户能解密。日志不记录密码、加密后的密码、Cookie 或 ticket。
- **可重复打开设置**：服务正在运行时双击 EXE，会打开现有设置窗口，可改账号密码、切换运营商、开关自启或停止后台服务。

## 使用

1. 从 [Releases](https://github.com/yeruismart/CampusNet-AutoLogin/releases) 下载最新版 ZIP 并解压。只需要 `CampusNetAutoLogin.exe`；建议放一个固定文件夹，不要在运行时移动它。
2. 双击 EXE。首次打开显示“校园网自动登录 · 设置”。
3. 填校园网账号和密码，点击 **读取可用运营商**。程序会用这套账号验证 CAS 并读取门户实际列表；这一步不会提交 `serviceLogin`。
4. 在下拉列表选择自己的运营商（本机账号已实测 **电信 ctcc**；移动 `cmcc`、联通 `unicom` 可动态读取和选择，但未用相应账号做端到端实测）。
5. 保持勾选“登录 Windows 后自动启动”，点击 **保存并登录**。成功后窗口关闭，后台静默运行。

之后开机进入 Windows 桌面后不用打开网页认证；发现被下线时自动重连。可以看到守护进程 `CampusNetAutoLogin.exe`（任务管理器），但正常情况下无窗口、无托盘图标。

本机升级说明：v1.0 的数据在 EXE 同目录，v1.1 会继续使用该目录以保留凭据和日志。全新使用时数据在 `%LOCALAPPDATA%\CampusNetAutoLogin`。

### 改设置、停止、卸载

- **服务在运行时双击 EXE**：打开设置，已填入保存的账号（密码隐藏）。修改后重新读取运营商并保存即可。
- **要打开设置但后台服务已停止**：在命令行运行 `CampusNetAutoLogin.exe --settings`。这是 v1.1 无参数启动兼容旧版快捷方式后的显式设置入口。
- **停止本次登录期间的自动重连**：设置窗口点“停止后台服务”。若仍启用开机自启，下次登录 Windows 会再次启动。
- **卸载**：先打开设置取消勾选开机自启并保存（或停止服务后手动删除 Startup 里的 `CampusNetAutoLogin.lnk`），结束 `CampusNetAutoLogin.exe`，然后删除 EXE 所在文件夹和 `%LOCALAPPDATA%\CampusNetAutoLogin` 数据目录（如使用 v1.0 旧数据则在其旧目录）。

### 关于无参数启动

- 无配置、无守护运行：启动设置向导。
- 已保存完整配置且守护未运行：无参数启动静默进入守护。这样 v1.0 留下的无参数 Startup 快捷方式升级后也不会在登录时弹窗口。
- 守护已在运行：再次双击 EXE 打开设置窗口。
- 显式 `--daemon` 总是进入守护模式；显式 `--settings` 总是打开设置。

## 数据与日志

全新 v1.1 安装：

```text
%LOCALAPPDATA%\CampusNetAutoLogin\
  credentials.dat   DPAPI CurrentUser 加密的账号密码
  settings.json     仅运营商 value/name，例如 {"service":"ctcc","serviceName":"电信"}
  campusnet.log     启动、掉线、登录成功/失败、退避；约 2 MB 轮转
```

v1.0 升级：继续使用旧版 EXE 同目录的数据，例如本机的 `CampusNet\credentials.dat`、`settings.json`、`campusnet.log`。

`credentials.dat` 是私密文件，不要上传或发给别人。日志通常只有事件和错误，但排错时仍不要公开完整个人日志。

## 实测结果

- Windows 11，本机校园网入口 `http://10.254.241.66`，账号所选运营商为**电信**。
- 2026-12-31 两次用门户下线接口真实断开当前电脑会话。最终构建（SHA-256 `ddf75466…`，无参数启动的 pid 6924）在 17:29 这次：从下线响应到公网恢复约 **21.7 秒**（包括等待 30 秒周期的轮询）；守护 17:29:40 记录掉线并读取到三个运营商，17:29:42 记录 `电信 (ctcc) + internet verified`。走向：新门户会话 → CAS → 动态列表精确匹配已保存的 `ctcc` → `serviceLogin` 成功 → 微软连通性验证通过。
- 守护实测无窗口，工作集约 30–40 MiB，CPU 累计时间接近零。
- 首次设置窗体用离屏预览和隔离自测验证；登录逻辑本身经过真实断网重连验收。未用真实账号测试移动、联通。

日志示例（实际输出，pid/时间会不同）：

```text
2026-12-31 17:27:32  startup: pid=6924 version=1.1.0
2026-12-31 17:27:32  daemon config: service=ctcc (电信)
2026-12-31 17:27:34  startup: internet already online
2026-12-31 17:29:40  offline detected: trying automatic login
2026-12-31 17:29:40  login: portal offered 电信 (ctcc), 移动 (cmcc), 联通 (unicom)
2026-12-31 17:29:42  login success: 电信 (ctcc) + internet verified
```

查看日志（全新安装路径）：

```powershell
Get-Content -Encoding UTF8 "$env:LOCALAPPDATA\CampusNetAutoLogin\campusnet.log" -Tail 30
```

## 适用条件与已知限制

- Windows 10 / 11（含系统自带 .NET Framework 4.x）。无管理员权限要求；不改 DNS、代理、路由、网卡或防火墙。
- 仅适用于该校当前“用户名密码 → CAS → 选择运营商”的门户流程；不是通用校园网客户端。
- **不是绝对不会掉线**：每 30 秒的小请求可能降低空闲判定概率，但无法保证阻止学校踢下线；核心保证是发现掉线后自动重连。
- 登录 Windows 用户后才会启动；尚未登录桌面、完全关机期间不会运行。锁屏/睡眠唤醒后守护仍会重新检测。
- 校园网限制一台设备在线：程序只用当前电脑、保存的账号重新认证，不借用其他设备，也不绕过终端数限制。
- 如果学校新增图形/短信验证码、双因素或更换登录页，程序会记录失败并退避，不尝试绕过；需手动登录或更新源码。
- 如果网线未插、Wi‑Fi 未连接或门户本身不可达，只能等待重试。
- 未签名 EXE 可能触发 SmartScreen；请从本仓库 Releases 下载或审查源码后自行构建。
- 仅保存凭据不保证账号仍有效。修改校园网密码后需打开设置更新。

## 构建与测试

要求 Windows 10/11 自带 Windows PowerShell 5.1 和 .NET Framework 4.x 的 `csc.exe`。无 Visual Studio、外部包或网络依赖。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

产物：`dist\CampusNetAutoLogin.exe`，脚本输出字节数和 SHA-256。本版构建为 55,296 字节，SHA-256 `ddf75466dfb096e397250b30f5810c49a07bc494bea1a9ed6932899aa5b769b6`。

隐藏维护/测试入口（不需要日常使用）：

- `--self-test --data-dir <一个路径名含 CampusNetSelfTest 的全新目录>`：隔离验证 DPAPI 凭据、AES、设置、运营商列表解析，不访问真实门户；输出 `selftest-result.txt`。
- `--ui-preview <png> [--ui-preview-options] --data-dir <全新目录>`：离屏渲染设置窗体的空状态/已发现运营商状态。
- `--probe`、`--login-once <ctcc|cmcc|unicom>`：针对真实门户的维护诊断；可能影响现有在线会话，普通用户不要运行。

## 仓库结构

```text
CampusNet-AutoLogin/
├─ src/CampusNetAutoLogin.cs   # 认证流程、守护、DPAPI、设置与启动快捷方式
├─ src/SettingsForm.cs        # v1.1 单 EXE WinForms 设置向导
├─ docs/PROTOCOL.md            # 已确认的 HTTP 认证流程与设计边界
├─ build.ps1 / build.cmd       # 用系统自带编译器构建
├─ LICENSE
└─ README.md
```

## 安全与许可

- 凭据只发给学校 CAS；请求直连校园门户和微软连通性测试地址，不走第三方服务器、无遥测。
- DPAPI 不能抵御同一 Windows 用户会话下的恶意软件或管理员。运行时必须在内存解密并向学校 CAS 提交密码，这是自动登录的必要条件。
- 仅用于自动化本人获授权的账号登录，遵守学校网络规定；不得共享账号、绕过认证或突破终端数限制。
- 以 [MIT License](LICENSE) 发布，按“现状”提供，不附带担保。
