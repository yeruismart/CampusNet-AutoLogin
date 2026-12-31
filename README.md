# CampusNet AutoLogin v1.2.0

面向**成都信息工程大学校园网当前锐捷 ePortal + CAS 认证页**的 Windows 后台自动认证工具。一个 EXE 完成首次设置，保存账号密码和运营商后，登录 Windows 时静默恢复认证，掉线时自动重连。

> 非学校、锐捷或运营商官方项目。门户可能更新，已验证流程见 [docs/PROTOCOL.md](docs/PROTOCOL.md)。

## 功能

- **单文件 EXE，首次打开就是设置向导**：填写校园网账号和密码，读取门户当前实际提供的运营商列表，选中自己的运营商后保存。
- **保存前测试登录**：点击“保存并登录”后真实提交所选运营商并验证联网，成功才保存本机设置。
- **开机自动认证**：首次设置默认勾选“登录 Windows 后自动启动”，在当前用户 Startup 文件夹创建带 `--daemon` 的快捷方式，在后台静默运行。不需要管理员权限，不是系统服务。
- **掉线自动重连**：守护每 30 秒做一次小流量连通性检查；确认离线时用已保存的运营商重新登录，再确认公网恢复。
- **低占用**：单个无窗口 .NET Framework 进程，空闲时主要休眠；不用浏览器或 PowerShell 循环。
- **本地有界日志（v1.2）**：只在 EXE 旁的 `logs` 文件夹按天写日志；不联网上传、无遥测。默认保留 7 天、最多占用 20 MB，可在设置窗口调整。
- **凭据保护**：账号和密码用 Windows DPAPI（CurrentUser）加密，只有本机同一个 Windows 用户能解密。日志不记录密码、加密后的密码、Cookie 或 ticket。
- **可重复打开设置**：服务正在运行时双击 EXE，会打开现有设置窗口，可改账号密码、切换运营商、调整日志保留期、打开日志文件夹、开关自启或停止后台服务。

## 使用

1. 从 [Releases](https://github.com/yeruismart/CampusNet-AutoLogin/releases) 下载最新版 ZIP 并解压。只需要 `CampusNetAutoLogin.exe`；建议放一个固定文件夹，不要在运行时移动它。
2. 双击 EXE。首次打开显示“校园网自动登录 · 设置”。如遇 SmartScreen 未签名提示，见下方说明。
3. 填校园网账号和密码，点击 **读取可用运营商**。程序会用这套账号验证 CAS 并读取门户实际列表；这一步不会提交 `serviceLogin`。
4. 在下拉列表选择自己的运营商（本机账号已实测 **电信 ctcc**；移动 `cmcc`、联通 `unicom` 可动态读取和选择，但未用相应账号做端到端实测）。
5. 按需调整“日志保留 __ 天 / 最多占用 __ MB”。保持勾选“登录 Windows 后自动启动”，点击 **保存并登录**。成功后窗口关闭，后台静默运行。

之后开机进入 Windows 桌面后不用打开网页认证；发现被下线时自动重连。可以看到守护进程 `CampusNetAutoLogin.exe`（任务管理器），但正常情况下无窗口、无托盘图标。

本机升级说明：数据目录会优先沿用已有的 v1.0 数据位置（EXE 同目录）；全新使用的账号和设置位于 `%LOCALAPPDATA%\CampusNetAutoLogin`。日志目录规则见下一节，v1.1 的旧日志会自动迁移到新日志文件夹。

### 改设置、停止、卸载

- **服务在运行时双击 EXE**：打开设置，已填入保存的账号（密码隐藏）。修改后重新读取运营商并保存即可。
- **要打开设置但后台服务已停止**：在命令行运行 `CampusNetAutoLogin.exe --settings`。这是无参数启动兼容旧版快捷方式后的显式设置入口。
- **日志设置**：设置窗口修改“日志保留（1–365 天）”和“最多占用（1–1024 MB）”，点击“保存并登录”后生效。点“打开日志文件夹”可直接查看本机实际日志位置。
- **停止本次登录期间的自动重连**：设置窗口点“停止后台服务”。若仍启用开机自启，下次登录 Windows 会再次启动。
- **卸载**：先打开设置取消勾选开机自启并保存（或停止服务后手动删除 Startup 里的 `CampusNetAutoLogin.lnk`），结束 `CampusNetAutoLogin.exe`，然后删除 EXE 所在文件夹里本程序的 EXE、`logs`、凭据和设置文件，以及 `%LOCALAPPDATA%\CampusNetAutoLogin` 数据目录（如使用 v1.0 旧数据则在其旧目录）。

### 关于无参数启动

- 无配置、无守护运行：启动设置向导。
- 已保存完整配置且守护未运行：无参数启动静默进入守护。这样旧版留下的无参数 Startup 快捷方式升级后也不会在登录时弹窗口。
- 守护已在运行：再次双击 EXE 打开设置窗口。
- 显式 `--daemon` 总是进入守护模式；显式 `--settings` 总是打开设置。

## 数据与日志

账号和设置的数据目录：

```text
%LOCALAPPDATA%\CampusNetAutoLogin\    # 全新使用（本机从 v1.0 升级时沿用旧的 EXE 同目录）
  credentials.dat   DPAPI CurrentUser 加密的账号密码
  settings.json     运营商与日志政策，例如 {"service":"ctcc","serviceName":"电信","logRetentionDays":7,"logMaxTotalMB":20}
```

日志始终优先保存在 **EXE 所在文件夹下的 `logs` 文件夹**（v1.2）：

```text
<EXE 所在目录>\logs\
  campusnet-YYYY-MM-DD.log         当天日志（本地时间）
  campusnet-YYYY-MM-DD-part001.log 单文件达到 1 MiB 后的轮转分片
  campusnet-legacy.log             从 v1.1 的 campusnet.log 迁移来的旧日志（只读保留，参与同一清理策略）
```

- 只保存在本机，不上传、不联网发送；只用文件 IO。设置窗口“打开日志文件夹”会打开实际位置。
- 默认 **保留 7 天、全部日志最多占用 20 MB**；设置窗口可设为 **1–365 天**、**1–1024 MB**。旧版 `settings.json` 没有这两个字段时自动取默认值。
- 每天一份日志；单个文件达到 1 MiB 时轮转到当天的 `-partNNN` 分片。每次写日志时清理：删除超过保留期的旧日志，然后在总量超过上限时从最旧的普通日志开始删除。
- **当天正在写的日志不会被删除**；如果当前文件本身已达到上限，实际占用可能短暂超过设定值。若 EXE 所在目录不可写，自动回退到 `%LOCALAPPDATA%\CampusNetAutoLogin\logs`。
- 只清理 `logs` 下的 `campusnet-*.log` 文件，不触碰凭据、设置或其他文件。日志只写事件、时间、错误和当前日志路径，不写账号密码、加密后的密码、Cookie 或 ticket。
- `credentials.dat` 是私密文件，不要上传或发给别人。日志通常只有事件和错误，但排错时仍不要公开完整个人日志。

## 关于 SmartScreen 与未签名 EXE

- 本版 EXE **没有代码签名**。Windows 可能显示“Windows 已保护你的电脑 / 阻止了无法识别的应用启动 / 发布者未知”。这来自 SmartScreen 对未知发布者和文件声誉的判断，**不代表已发现病毒**。
- **会不会影响自启**：SmartScreen 不会改动设置或自启快捷方式，但若它拦截了 EXE 的启动，后台守护就无法运行。因此不能保证未签名文件在所有机器上都能完全不受拦截地自启。本机 v1.2 的 Startup 快捷方式已明确设为 `--daemon`、窗口样式最小化。
- **如何消除**：可靠方式是给 EXE 做受信任的 Authenticode 代码签名并建立声誉（公开受信任的代码签名证书通常需要向 CA 验证身份，EV 证书更利于 SmartScreen 声誉；新证书的声誉需要时间积累）。自签名证书只适合本机开发测试，不能当作对所有机器都有效的 SmartScreen 解决方案。应用本身未附带签名私钥或证书。
- 如确认 EXE 来自可信来源且校验值相符，可在提示中点“更多信息 → 仍要运行”；不要关闭 SmartScreen 或添加宽泛的 Defender 排除。也可把构建产物提交 Microsoft 误报分析，但不保证立即消除提示。
- 本版产物 64,000 字节，SHA-256 `3c5a9271969873c66d419c133197d7994dcd080793c5a85fd2651747a85c6b29`。

## 实测结果

- Windows 11，本机校园网入口 `http://10.254.241.66`，账号所选运营商为**电信**。
- 2026-12-31，v1.1 多次经门户下线接口真实断开并在约 20 秒左右自动恢复；v1.2.0 实装 pid 30080 于 21:52:58 发现被下线、读取到电信/移动/联通选项、21:53:01 记录 `login success: 电信 (ctcc) + internet verified`，随后独立请求微软连通性测试返回 HTTP 200。
- v1.2.0 守护无窗口，工作集约 34 MiB、私有内存约 24 MiB，空闲时 CPU 累计时间接近零。
- `--self-test` 隔离自测通过（`PASS v1.2.0 selftest done`）：设置含日志字段往返、旧版设置缺字段回退默认值、日志写入 EXE 旁 `logs`、保留期过期删除、容量上限从最旧删除、当前/较新文件保留、日志不含明文密码，以及 DPAPI/AES/运营商解析。
- 设置窗口用离屏 GUI 预览检查（v1.2 新日志路径、数值框和按钮完整可见）；真实断网重连通过。未用真实账号测试移动、联通；本机未执行真实重启，自启快捷方式已核对目标与 `--daemon` 参数。

日志示例（实际输出，pid/时间会不同）：

```text
2026-12-31 21:52:24  startup: pid=30080 version=1.2.0
2026-12-31 21:52:24  daemon config: service=ctcc (电信); logs=C:\Users\14821\Desktop\联网\CampusNet\logs; keepDays=7; maxMB=20
2026-12-31 21:52:26  startup: internet already online
2026-12-31 21:52:58  offline detected: trying automatic login
2026-12-31 21:52:58  login: portal offered 电信 (ctcc), 移动 (cmcc), 联通 (unicom)
2026-12-31 21:53:01  login success: 电信 (ctcc) + internet verified
```

查看当天日志（PowerShell，UTF-8）：

```powershell
$logs = Join-Path $PWD "logs"   # 在 EXE 所在目录运行
$day = Get-Date -Format yyyy-MM-dd
Get-ChildItem -LiteralPath $logs -Filter "campusnet-$day*.log" |
  Sort-Object Name | ForEach-Object { Get-Content -Encoding UTF8 -LiteralPath $_.FullName -Tail 30 }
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

产物：`dist\CampusNetAutoLogin.exe`，脚本输出字节数和 SHA-256。本版构建为 **64,000 字节**，SHA-256 `3c5a9271969873c66d419c133197d7994dcd080793c5a85fd2651747a85c6b29`。

隐藏维护/测试入口（不需要日常使用）：

- `--self-test --data-dir <一个路径名含 CampusNetSelfTest 的全新目录>`：隔离验证 DPAPI 凭据、AES、设置、本地日志保留/容量清理和运营商列表解析，不访问真实门户；输出 `selftest-result.txt`。请在独立目录用新 EXE 运行，测试会在 EXE 旁创建测试日志。
- `--ui-preview <png> [--ui-preview-options] --data-dir <全新目录>`：离屏渲染设置窗体的空状态/已发现运营商状态。
- `--probe`、`--login-once <ctcc|cmcc|unicom>`：针对真实门户的维护诊断；可能影响现有在线会话，普通用户不要运行。

## 仓库结构

```text
CampusNet-AutoLogin/
├─ src/CampusNetAutoLogin.cs   # 认证流程、守护、DPAPI、设置与启动快捷方式
├─ src/SettingsForm.cs         # 单 EXE WinForms 设置向导（v1.2 加日志政策控件）
├─ src/LocalLog.cs             # v1.2 本地按日日志、轮转和保留期/容量清理
├─ docs/PROTOCOL.md            # 已确认的 HTTP 认证流程与设计边界
├─ build.ps1 / build.cmd       # 用系统自带编译器构建
├─ CHANGELOG.md
├─ LICENSE
└─ README.md
```

## 安全与许可

- 凭据只发给学校 CAS；请求直连校园门户和微软连通性测试地址，不走第三方服务器、无遥测。日志只落本机硬盘。
- DPAPI 不能抵御同一 Windows 用户会话下的恶意软件或管理员。运行时必须在内存解密并向学校 CAS 提交密码，这是自动登录的必要条件。
- 仅用于自动化本人获授权的账号登录，遵守学校网络规定；不得共享账号、绕过认证或突破终端数限制。
- 以 [MIT License](LICENSE) 发布，按“现状”提供，不附带担保。