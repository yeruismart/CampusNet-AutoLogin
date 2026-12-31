# 校园网认证流程笔记（v1.1.0）

本文记录通过门户前端资源和实际请求确认的认证流程，供审计、排查和门户升级时参考。**不要提交真实账号、密码、Cookie、ticket、一次性 token 或含这些内容的抓包。**

## 范围与实现入口

- 门户：`http://10.254.241.66`，当前为锐捷 ePortal + CAS 登录页，仅校园内网可达。
- 当前流程：用户名 + 密码 → CAS → 从门户实际返回的运营商列表选择已保存的运营商 → 提交并验证公网连通。
- `src/CampusNetAutoLogin.cs`：`Program.LoginFlow.Prepare(username,password)` 走到运营商选择并返回 `List<ProviderOption>`；`Complete(serviceValue)` 只提交本次实际列表中的 value，并验证联网。设置向导用这两个方法先读取列表、再由用户保存选择。
- `TryLoginOnce` 供守护和隐藏维护入口使用：读取已保存的 `settings.json` 中 `service`（例如 `ctcc`），在本次动态列表里精确匹配 value 后调用 `Complete`。v1.0 的“只认电信”缺陷已经移除。
- 不下载或运行门户任意 JavaScript；只用 HTTP 请求复现必要步骤。

## 1. 取得 ePortal 会话

```http
GET /eportal/index.jsp?wlanuserip=<本机IPv4>
```

成功返回 302，`Location` 指向 `/portal/portal-main?...`，带 `sessionId`、`userIp`、`nasIp`、`customPageId` 等参数；响应设置 `JSESSIONID`（Path=/eportal）。Cookie 仅在内存 `CookieContainer`，不写盘。程序随后 GET `Location` 指向的页面。

本机 IPv4 用 UDP socket connect 门户地址后读 `LocalEndPoint` 得到，避免 DHCP 更换地址后沿用旧值；UDP connect 只做本地路由选择，不发送登录数据。`wlanuserip` 是取得会话的关键，不依赖固定的 wlanacname。

## 2. 推进工作流

```http
POST /eportal/workFlow/getCurrentNode
Content-Type: application/json

{"sessionId":"<sessionId>","flowKey":"portal_auth"}
```

`data.currentNodePath` 首次应为 `authenticate`；CAS 成功并 GET ticket URL 后再次查询，应为 `serviceSelection`。

## 3. 获取并提交 CAS 登录页

用 `flowSessionId=<sessionId>` 等参数 GET `/cas-sso/login`，解析 HTML：

- `p#login-croypto`：Base64 密钥材料，解码后 16 字节，每次重新取。
- `p#login-page-flowkey`：表单 `execution`，每次重新取。
- `p#captcha-url`：实测为空；若出现验证码，v1.1 停止此次自动登录并提示人工处理，不尝试绕过。
- `p#current-login-type`：本次为 `UsernamePassword`。

加密与门户前端一致：`CryptoJS.AES.encrypt(plain, Base64.parse(croypto), {mode: ECB, padding: Pkcs7})`。C# 用 AES-128-ECB + PKCS7，输出 Base64。密码原文和固定 JSON 字符串 `{}`（`captcha_payload`）分别加密。

向同一 CAS URL POST `application/x-www-form-urlencoded`：`username`、`password`（密文）、`captcha_payload`（密文）、`croypto`、`type=UsernamePassword`、`_eventId=submit`、`geolocation=`、`execution=<flowkey>`、`captcha_code=`。

成功返回 302，`Location` 为 `/portal/assets/auth-success.html?ticket=...`；GET 这个 ticket URL 应为 200 的静态成功页。程序不依赖该页的 JavaScript，直接查询下一工作流节点。`croypto`、`flowkey` 一次性使用，禁止写入日志或复用。

## 4. 动态读取运营商并提交

`getCurrentNode` 返回 `serviceSelection` 后，POST `/eportal/network/serviceSelection`，正文 `{"sessionId":"<sessionId>"}`。响应 `data` 是对象数组，当前实测为：

| key（显示名） | value |
|---|---|
| 电信 | `ctcc` |
| 移动 | `cmcc` |
| 联通 | `unicom` |

`ParseServiceOptions` 遍历 `System.Collections.IEnumerable`（不能仅假定 JSON 数组一定反序列化为 `object[]`），保留门户返回的 key/value。设置向导把实际读取的列表显示给用户；用户的选择保存为 `settings.json` 的 `service`/`serviceName`。本机真实账号只验证过电信；其他两家能读取和选择，但未用对应账号端到端验证。

POST `/eportal/network/serviceLogin`，正文 `{"sessionId":"<sessionId>","service":"<所选value>"}`。只有 HTTP 200、外层 `code == 200`、`data.authResult == "success"` 才是服务端接受；随后最多 5 次、每次间隔约 1 秒 GET `http://www.msftconnecttest.com/connecttest.txt`，必须 HTTP 200 且正文包含 `Microsoft Connect Test` 才判定联网成功。强制门户返回的 200 HTML 不算成功。

## 5. 在线检测、守护与退避

- 默认守护模式每 30 秒做一次上述小流量公网验证；在线检查 60 次后写一行 heartbeat（约 30 分钟），不逐次刷日志。
- 不确定时先等约 2 秒复查一次；确认离线且 `NetworkInterface.GetIsNetworkAvailable()` 为真才重新开始完整登录。登录每次使用新门户 session/Cookie。
- 登录失败按 10、20、40、80、160、300 秒退避（上限 300 秒），成功恢复 30 秒检查。失败之后下一次尝试重新获取状态，不复用一次性的流程对象。
- 成功日志形如 `login success: 电信 (ctcc) + internet verified`；没有密码、密文、Cookie、ticket 或完整账号。
- 程序不调用 `/eportal/network/offline`；它只用于开发期受控下线验收。也不依赖只在门户前端出现过名称的 `/portal/portalAuthen/keepAlive` 或第三方保活服务。
- 完成的登录 session 可能被服务端消费；之后另查 `userOnline` 可能不代表当前认证。程序的在线判据是公网验证页的正确内容。
- 30 秒小流量请求或可减少空闲判定的机会，但学校策略未知，不能保证绝不掉线；保证的是发现掉线后自动重连。

## 6. v1.1 设置、凭据、自启与启动模式

- 单 EXE 是 WinForms 设置向导 + 后台守护；无需管理员权限，不注册系统服务。
- 首次运行无凭据显示设置。账号密码保存前用 CAS 实际校验；点击“保存并登录”才 `Complete` 正式提交所选运营商并验证联网。
- `credentials.dat`：UTF-8 JSON `{username,password}` 经 Windows DPAPI `Protect(..., CurrentUser)` 加密；运行时才解密。`settings.json` 仅保存 service/value。日志不写凭据。
- 全新安装数据目录 `%LOCALAPPDATA%\CampusNetAutoLogin`；如 EXE 同目录存在 v1.0 数据，则继续使用同目录旧数据以支持升级。`--data-dir` 只用于隔离测试或显式覆盖。
- 自启用当前用户 Startup 的 `CampusNetAutoLogin.lnk`，目标为 EXE，默认参数 `--daemon`、窗口样式最小化。只要求用户登录后启动；不是开机 SYSTEM 服务。
- 启动模式：`--daemon` 强制守护；`--settings` 强制设置；无参数首次（无配置或未配置完整）显示设置；已有完整配置且守护未运行时静默进入守护（兼容 v1.0 无参数 Startup 快捷方式）；已有守护运行时双击打开设置。
- 单实例 Mutex：`Local\CampusNetAutoLogin`；另有 `Local\CampusNetAutoLogin.UI` 和用于停止通知的 `Local\CampusNetAutoLogin.Shutdown`。
- 维护入口：`--self-test`（隔离自测，不联网）、`--ui-preview`、`--probe`、`--login-once`。后两者可能影响现有在线会话，不在日常使用范围。

## 排查

查看日志：全新安装为 `%LOCALAPPDATA%\CampusNetAutoLogin\campusnet.log`，v1.0 升级为 EXE 同目录。若门户升级，优先对照浏览器开发者工具 Network 面板逐项看 index 302 参数、工作流节点、CAS 字段、服务列表和 success 判据是否变化。新增验证码或二次验证时不应绕过，需要人工登录或重新评估。
