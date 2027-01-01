# CampusNet AutoLogin v1.5.0

面向**成都信息工程大学校园网当前锐捷 ePortal + CAS 认证页**的 Windows 后台自动认证工具。一个 EXE 完成首次设置，保存账号密码和运营商后，登录 Windows 时静默恢复认证，掉线时自动重连。

> 非学校、锐捷或运营商官方项目。门户可能更新，已验证流程见 [docs/PROTOCOL.md](docs/PROTOCOL.md)。

## 功能

- **单文件 EXE，首次打开就是设置向导**：填写校园网账号和密码，读取门户当前实际提供的运营商列表，选中自己的运营商后保存。
- **保存前测试登录**：点击“保存并登录”后真实提交所选运营商并验证联网，成功才保存本机设置。
- **开机自动认证（三保险）**：首次设置默认勾选“登录 Windows 后自动启动”。v1.5 同时注册 **当前用户登录计划任务 `\CampusNetAutoLogin`**（主入口，`Schedule.Service` COM 直接注册，不用 PowerShell/cmd/schtasks 外壳；LogonTrigger 当前用户 SID、`Delay=PT0S` 零延迟、InteractiveToken/LeastPrivilege、`MultipleInstances=IgnoreNew`、电池不限制、`StartWhenAvailable=true`、`ExecutionTimeLimit=PT0S`，动作直接运行 `"EXE" --daemon --autostart=task`），并写入 `HKCU\...\Run`（`--autostart=run`）和 Startup 快捷方式（`--autostart=shortcut`）作备援。守护启动后按 `settings.json` 的 `autoStart` 自愈缺失/失效入口；尊重禁用状态（`Task.Enabled=false`、`LogonTrigger.Enabled=false` 或 `StartupApproved` 禁用都会被守护自愈跳过，绝不覆盖；设置里重新显式启用才会重新启用并清除自有禁用标记）。重复实例靠互斥量去重并写审计日志，后台静默运行，不需要管理员权限，不是系统服务。
- **掉线自动重连**：守护每 30 秒做一次小流量连通性检查；确认离线时用已保存的运营商重新登录，再确认公网恢复。
- **低占用**：单个无窗口 .NET Framework 进程，空闲时主要休眠；不用浏览器或 PowerShell 循环。
- **应用图标（v1.4）**：WorkBuddy ImageGen 生成的蓝色圆角盾牌图标（Wi‑Fi、闭锁与循环箭头）已嵌入 EXE，并显示在设置窗口标题栏；内含 16–256 px 九档尺寸，不增加后台进程或联网行为。
- **本地有界日志（v1.2+）**：默认在 EXE 旁的 `logs` 文件夹按天写日志；不联网上传、无遥测。默认保留 7 天、最多占用 20 MB，可在设置窗口调整。
- **自选本地日志目录与导出（v1.3）**：设置窗口可直接编辑或浏览日志目录，点“应用日志设置”立即保存并切换；也可把当前日志打包导出为自选的本地 ZIP，不包含账号、密码、凭据或设置，不自动上传。
- **凭据保护**：账号和密码用 Windows DPAPI（CurrentUser）加密，只有本机同一个 Windows 用户能解密。日志不记录密码、加密后的密码、Cookie 或 ticket。
- **可重复打开设置**：服务正在运行时双击 EXE，会打开现有设置窗口，可改账号密码、切换运营商、调整日志目录与保留期、打开日志目录、导出日志、开关自启或停止后台服务。

## 使用

1. 从 [Releases](https://github.com/yeruismart/CampusNet-AutoLogin/releases) 下载最新版 ZIP 并解压。只需要 `CampusNetAutoLogin.exe`；建议放一个固定文件夹，不要在运行时移动它。
2. 双击 EXE。首次打开显示“校园网自动登录 · 设置”。如遇 SmartScreen 未签名提示，见下方说明。
3. 填校园网账号和密码，点击 **读取可用运营商**。程序会用这套账号验证 CAS 并读取门户实际列表；这一步不会提交 `serviceLogin`。
4. 在下拉列表选择自己的运营商（本机账号已实测 **电信 ctcc**；移动 `cmcc`、联通 `unicom` 可动态读取和选择，但未用相应账号做端到端实测）。
5. 按需修改“日志目录”（可点“浏览…”自选文件夹），并调整“日志保留 __ 天 / 最多占用 __ MB”。保持勾选“登录 Windows 后自动启动”，点击 **保存并登录**。成功后窗口关闭，后台静默运行。

之后开机进入 Windows 桌面后不用打开网页认证；发现被下线时自动重连。可以看到守护进程 `CampusNetAutoLogin.exe`（任务管理器），但正常情况下无窗口、无托盘图标。

本机升级说明：数据目录会优先沿用已有的 v1.0 数据位置（EXE 同目录）；全新使用的账号和设置位于 `%LOCALAPPDATA%\CampusNetAutoLogin`。日志目录规则见下一节，v1.1 的旧日志会自动迁移到新日志文件夹。

### 改设置、停止、卸载

- **服务在运行时双击 EXE**：打开设置，已填入保存的账号（密码隐藏）。修改后重新读取运营商并保存即可。
- **要打开设置但后台服务已停止**：在命令行运行 `CampusNetAutoLogin.exe --settings`。这是无参数启动兼容旧版快捷方式后的显式设置入口。
- **日志设置**：在设置窗口直接编辑“日志目录”或点“浏览…”选文件夹；也可改“日志保留（1–365 天）”和“最多占用（1–1024 MB）”。“应用日志设置”会立即保存到 `settings.json` 并重启后台服务，不需要重新测试账号或运营商，也不改原账号配置。只改文字不会立刻生效；点“恢复默认目录”只把默认路径填入输入框，仍需点应用。“打开日志目录”会打开当前实际位置。
- **导出日志**：点“导出日志…”选择保存位置和 ZIP 文件名。ZIP 只打包当前实际日志目录中的 `campusnet-*.log` 和一个 `export-info.txt` 导出说明（版本、导出时间、目录、保留策略、文件清单），不含账号、密码、DPAPI 凭据、Cookie、ticket 或 `settings.json`。导出只写本机你选择的文件，不会上传或改变日志设置。
- **只改日志目录/保留期**：用“应用日志设置”即可；输入路径不可用时会提示原因，不会保存无效路径。新目录从应用后开始写入，旧目录已有日志不会被移动或删除。
- **停止本次登录期间的自动重连**：设置窗口点“停止后台服务”。若仍启用开机自启，下次登录 Windows 会再次启动。
- **卸载**：先打开设置取消勾选开机自启并保存（程序会按“先删除并回读确认、再清自有禁用标记”的顺序删除计划任务 `\CampusNetAutoLogin`、`HKCU` Run 值与 Startup 里的 `CampusNetAutoLogin.lnk`；某项删除失败会保留其原禁用标记并汇总报错，也可在任务管理器/任务计划程序手动确认清理），结束 `CampusNetAutoLogin.exe`，然后删除 EXE 所在文件夹里本程序的 EXE、`logs`、凭据和设置文件，以及 `%LOCALAPPDATA%\CampusNetAutoLogin` 数据目录（如使用 v1.0 旧数据则在其旧目录）。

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
  settings.json     运营商与日志设置，例如 {"service":"ctcc","serviceName":"电信","logRetentionDays":7,"logMaxTotalMB":20,"logDirectory":"D:\\CampusNetLogs"}
```

日志默认保存在 **EXE 所在文件夹下的 `logs` 文件夹**；v1.3 可在设置中改为其他本地文件夹：

```text
<EXE 所在目录>\logs\
  campusnet-YYYY-MM-DD.log         当天日志（本地时间）
  campusnet-YYYY-MM-DD-part001.log 单文件达到 1 MiB 后的轮转分片
  campusnet-legacy.log             从 v1.1 的 campusnet.log 迁移来的旧日志（只读保留，参与同一清理策略）
```

- 只保存在本机，不上传、不联网发送；只用文件 IO。设置窗口“打开日志目录”会打开实际位置。
- **自定义目录（v1.3）**：`logDirectory` 为空或不存在时使用 `<EXE 所在目录>\logs`。设置窗口“浏览…”选择或手动输入后点“应用日志设置”，新日志立即写入新位置（必要时创建目录），并记住 `settings.json` 的 `logDirectory`。只接受绝对文件夹路径，不能是已有普通文件。若所选目录以后不可写，程序会回退到 `<EXE 所在目录>\logs`，再不行回退到 `%LOCALAPPDATA%\CampusNetAutoLogin\logs`，并在日志中提示；修正路径并应用即可。
- **旧日志不迁移**：修改目录不会复制、移动或删除原目录日志；从生效时起新日志写入新目录，旧目录按原处保留。清理只作用于当前使用目录里的 `campusnet-*.log`。
- 默认 **保留 7 天、全部日志最多占用 20 MB**；设置窗口可设为 **1–365 天**、**1–1024 MB**。旧版 `settings.json` 没有这些字段时自动取默认值。
- **导出（v1.3）**：设置窗口“导出日志…”或命令行 `--export-logs <目标ZIP>`。只读取当前实际日志目录的 `campusnet-*.log`，另加 `export-info.txt`（版本、导出时间、目录、保留策略、清单），不含凭据、Cookie、ticket 或设置文件。导出文件只留在你选的本地路径，不会上传；空目录会提示没有可导出的日志。
- 每天一份日志；单个文件达到 1 MiB 时轮转到当天的 `-partNNN` 分片。每次写日志时清理：删除超过保留期的旧日志，然后在总量超过上限时从最旧的普通日志开始删除。
- **当天正在写的日志不会被删除**；如果当前文件本身已达到上限，实际占用可能短暂超过设定值。若 EXE 所在目录不可写，自动回退到 `%LOCALAPPDATA%\CampusNetAutoLogin\logs`。
- 只清理当前日志目录下的 `campusnet-*.log` 文件，不触碰凭据、设置或其他文件。日志只写事件、时间、错误和当前日志路径，不写账号密码、加密后的密码、Cookie 或 ticket。
- `credentials.dat` 是私密文件，不要上传或发给别人。日志通常只有事件和错误，但排错时仍不要公开完整个人日志。

## 关于 SmartScreen 与未签名 EXE

- 本版 EXE **没有代码签名**。Windows 可能显示“Windows 已保护你的电脑 / 阻止了无法识别的应用启动 / 发布者未知”。这来自 SmartScreen 对未知发布者和文件声誉的判断，**不代表已发现病毒**。
- **会不会影响自启**：SmartScreen 不会改动设置或自启快捷方式，但若它拦截了 EXE 的启动，后台守护就无法运行。因此不能保证未签名文件在所有机器上都能完全不受拦截地自启。本机 v1.2 的 Startup 快捷方式已明确设为 `--daemon`、窗口样式最小化。
- **如何消除**：可靠方式是给 EXE 做受信任的 Authenticode 代码签名并建立声誉（公开受信任的代码签名证书通常需要向 CA 验证身份，EV 证书更利于 SmartScreen 声誉；新证书的声誉需要时间积累）。自签名证书只适合本机开发测试，不能当作对所有机器都有效的 SmartScreen 解决方案。应用本身未附带签名私钥或证书。
- 如确认 EXE 来自可信来源且校验值相符，可在提示中点“更多信息 → 仍要运行”；不要关闭 SmartScreen 或添加宽泛的 Defender 排除。也可把构建产物提交 Microsoft 误报分析，但不保证立即消除提示。
- v1.4.0 图标版产物为 219,136 字节，SHA-256 `a00405c5f43750bca3f7786217dfebcb81426e094ab7c4b426adead1c4d79177`（v1.5.0 自启可靠性增强后产物大小与哈希见“构建与测试”一节）。加入图标不会改变 EXE 的未签名状态或 SmartScreen 声誉。

## 实测结果

- Windows 11，本机校园网入口 `http://10.254.241.66`，账号所选运营商为**电信**。
- 2026-12-31，v1.1 多次经门户下线接口真实断开并在约 20 秒左右自动恢复；v1.2.0 实装 pid 30080 于 21:52:58 发现被下线、读取到电信/移动/联通选项、21:53:01 记录 `login success: 电信 (ctcc) + internet verified`，随后独立请求微软连通性测试返回 HTTP 200。
- v1.2.0 守护无窗口，工作集约 34 MiB、私有内存约 24 MiB，空闲时 CPU 累计时间接近零。
- `--self-test` 隔离自测通过（v1.3.0：`PASS v1.3.0 selftest done`）：日志保留/轮转清理、自定义绝对目录规范化与持久化、拒绝相对路径或普通文件、实际写入自定义目录、ZIP 加入当前日志但绝不含凭据/设置/明文密码，以及 DPAPI/AES/运营商解析。
- v1.3.0 另用隔离 CLI 实测 `--export-logs` 生成 670 字节 ZIP（仅 `export-info.txt` 与 1 个日志，日志自身追加导出成功记录）。本机已于 22:12 从 v1.2.0 升级并启动 v1.3.0（pid 27988，`startup: internet already online`，无主窗口，工作集约 35.6 MiB、私有内存约 25.6 MiB）。对生产日志实际运行 `--export-logs` 成功（退出码 0，2238 字节 ZIP，仅 `export-info.txt`、当天日志和 `campusnet-legacy.log`，无凭据/设置；日志追加 `export: success`）。设置窗口用离屏 GUI 预览检查，v1.3 新日志目录行、四个按钮与底部控件完整可见；实际受控下线自动重登验证沿用 v1.2.0（v1.3 未改认证流程）。未用真实账号测试移动、联通；本机未执行真实重启，自启快捷方式已核对目标与 `--daemon` 参数。
- v1.4.0 图标验收：WorkBuddy ImageGen 母版的九档 ICO（16/20/24/32/40/48/64/128/256 px）逐帧确认 RGBA 与透明通道可用；隔离 `--self-test` 输出 `PASS v1.4.0 selftest done`；`ExtractAssociatedIcon` 从新 EXE 实际提取出 32×32 图标，深色/浅色背景、16–128 px 预览与两种离屏设置窗口（606×725）的标题栏图标均已目视检查。本机于 23:01 从 v1.3.0 升级并启动 v1.4.0（pid 21568；`startup: internet already online`；无窗口；工作集约 33.4 MiB，私有内存约 24.0 MiB）。v1.4.0 只更改图标资源、标题栏图标显示和版本号，没有修改认证/日志逻辑，未重新做受控下线测试。
- v1.5.0 开机自启可靠性修复（2027-01-01，WorkBuddy 实现、DSH 审查并要求修复、独立实装验收）：从 v1.4.0 升级到 v1.5.0，生产 SHA-256 `23d84f998910e1642b71886eb7722deba781cf70e6fcd13278410ba728f38314`，253,952 字节、FileVersion 1.5.0.0。DSH 在正常用户完整性下独立运行全新隔离自测得到 `PASS v1.5.0 selftest done`、退出码 0，前后真实启动项/任务无变化、零残留。真实升级首启由计划任务来源启动（`source=task pid=29052 ... mutex=acquired`）：发现 `task=missing run=missing shortcut=invalid(args mismatch)` 后自动补齐 `CampusNetAutoLogin` 登录任务、HKCU Run 与 Startup 快捷方式，最终三项 `enabled`。\CampusNetAutoLogin 的 XML/COM 读回确认登录触发器启用、当前用户 InteractiveToken/LeastPrivilege、直接执行 EXE `--daemon --autostart=task`、IgnoreNew、电池不限制、StartWhenAvailable、ExecutionTimeLimit=PT0S。实际按需运行最终任务：重复实例 `pid=29928 ... source=task ... mutex=busy duplicate=true` 退出 0；正式守护 `pid=29148` 启动并记录 `state task=enabled run=enabled shortcut=enabled`、heal 三项 `ok`、`internet already online`，无窗口、只保留一个常驻进程。16:40:19 通过门户接口真实下线后，16:40:45 守护发现离线，16:40:47 记录 `login success: 电信 (ctcc) + internet verified`，16:40:48 独立微软 HTTP 探测确认恢复（距下线调用约 28.5 秒，包含轮询等待），守护仍是 pid 29148，Working Set 约 22 MiB、Private Memory 约 26 MiB。**真实重启自动自启验收通过**：经用户同意，2027-01-01 16:51:38 系统重启。16:51:54 Windows 计划任务自动启动生产 EXE（pid 14044，无人工打开 EXE、无手动认证；系统记录进程启动时间 16:51:54.215，日志 `source=task`、`sinceBootMs=20468`、`mutex=acquired`）。守护日志记录 `startup: pid=14044 version=1.5.0` → `state task=enabled run=enabled shortcut=enabled` → `heal ... task=ok run=ok shortcut=ok final[task=enabled run=enabled shortcut=enabled]` → `config: service=ctcc (电信)` → 16:52:00 `startup: internet already online`。同一重启会话稍后还分别记录 `source=run`（16:52:42，pid 11108）和 `source=shortcut`（16:52:48，pid 2920）两次 `mutex=busy duplicate=true`，证明三入口都实际被 Windows 调用且单实例去重有效。独立核对 `\CampusNetAutoLogin` 的 Last Run Time=16:51:54、Status=Running、Logon Mode=Interactive only、Task State=Enabled；只有一个无窗口守护，微软连通性测试 HTTP 200 / `Microsoft Connect Test`。这次验收只更新文档，生产 EXE、ZIP 与代码提交哈希未变。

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

产物：`dist\CampusNetAutoLogin.exe`，脚本输出字节数和 SHA-256。本机 v1.5.0 构建为 **253,952 字节**，SHA-256 `23d84f998910e1642b71886eb7722deba781cf70e6fcd13278410ba728f38314`（未签名程序每次编译嵌入的 MVID 不同，重编译哈希会变化）。`build.ps1` 会从 `assets\app.ico` 嵌入图标；编译仍不依赖外部包。若要重新导出 ICO，可用 `python tools/make_icon.py`（仅维护图标时需要 Pillow 10+，本机用 Pillow 12.3 测试）。

隐藏维护/测试入口（不需要日常使用）：

- `--self-test --data-dir <一个路径名含 CampusNetSelfTest 的全新目录>`：隔离验证 DPAPI 凭据、AES、设置（含 `autoStart`）、本地日志保留/容量清理、自定义日志目录与 ZIP 导出及运营商列表解析，不访问真实门户；自启部分使用隔离 `HKCU\Software\CampusNetAutoLoginSelfTest_<guid>` 键树、临时目录 `SelfTest` lnk 和唯一临时任务 `\CampusNetAutoLoginSelfTest_<guid>`（只做注册/读回/禁用识别/显式重开/删除与残留断言，**绝不运行该临时任务**），结束后核验全部清理；绝不触碰真实 `\CampusNetAutoLogin` 任务、真实 Run 键或真实 Startup lnk。输出 `selftest-result.txt`。请在独立目录用新 EXE 运行，测试会在 EXE 旁创建测试日志。
- `--export-logs <目标ZIP路径>`：按当前设置导出本机日志 ZIP（不打开界面、不上传）；目标父目录不存在会自动创建，完成后在日志写成功记录。
- `--ui-preview <png> [--ui-preview-options] --data-dir <全新目录>`：离屏渲染设置窗体的空状态/已发现运营商状态。
- `--probe`、`--login-once <ctcc|cmcc|unicom>`：针对真实门户的维护诊断；可能影响现有在线会话，普通用户不要运行。

## 仓库结构

```text
CampusNet-AutoLogin/
├─ src/CampusNetAutoLogin.cs   # 认证流程、守护、DPAPI、设置与启动快捷方式
├─ src/SettingsForm.cs         # 单 EXE WinForms 设置向导（v1.3 加日志目录、应用与导出）
├─ src/LocalLog.cs             # 本地按日日志、轮转/清理、自选目录与 ZIP 导出
├─ assets/                    # WorkBuddy ImageGen 图标母版、多尺寸 ICO 与透明 256 px PNG
├─ tools/make_icon.py         # 仅维护图标时，从透明母版重建 ICO（Pillow）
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