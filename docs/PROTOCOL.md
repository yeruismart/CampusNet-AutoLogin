# 校园网认证流程笔记

本文记录编写时通过门户前端资源和实际请求确认的流程，供审计、学习和门户升级时排查。**不要提交真实账号、密码、Cookie、ticket、一次性 token 或含这些内容的抓包。**

## 范围

- 校园门户基址：`http://10.254.241.66`（HTTP，仅校园内网）
- 客户端：Windows 电脑，本机 IPv4 由 UDP socket connect 门户地址后读取本地端点得到；无需硬编码 10.x 地址。
- 用户流程：用户名 + 密码 → CAS → 选择服务 → “电信”（服务值 `ctcc`）→ 完成。
- 具体实现见 `src/CampusNetAutoLogin.cs` 中 `TryLoginOnce`。

## 1. 取得 ePortal 会话

```http
GET /eportal/index.jsp?wlanuserip=<本机IPv4>
```

成功返回 302，`Location` 指向 `/portal/portal-main?...`，查询参数包含 `sessionId`、`userIp`、`nasIp`、`customPageId` 等；响应设下 `JSESSIONID`（Path=/eportal）。会话 Cookie 保存在内存中的 `CookieContainer`，每次运行重新获取，不写盘。

随后代码会 GET 一次 `Location` 指向的 `portal-main` 页面，并为后续 `getCurrentNode` 请求保留该会话。UDP connect 只是本地路由选择，不发送登录数据；拿不到可用 IPv4 时程序日志会报错并等待下次重试。

## 2. 推进门户工作流

`http
POST /eportal/workFlow/getCurrentNode
Content-Type: application/json

{"sessionId":"<sessionId>","flowKey":"portal_auth"}
```

响应 `data.currentNodePath` 应为 `authenticate`。登录完成后，用同一 `sessionId` 再查一次，应按流程得到 `serviceSelection`。

## 3. 获取并提交 CAS 登录页

使用新的 `flowSessionId` 打开 CAS 登录页（附加 `customPageId`、`nasIp`、`userIp`、`language=zh-CN`、`accept-language=zh-CN`、毫秒时间戳等参数）。页面中的关键一次性值通过以下 HTML 节点读取：

- `p#login-croypto`：Base64 编码的 AES 密钥材料（解码后 16 字节）
- `p#login-page-flowkey`：表单的 `execution` token
- `p#captcha-url`：当前实测为空；若出现验证码，本项目暂停本次自动登录，不尝试破解
- `p#current-login-type`：`UsernamePassword`

加密与门户前端一致：`CryptoJS.AES.encrypt(plain, Base64.parse(croypto), {mode: ECB, padding: Pkcs7})`。C# 实现为 AES-128-ECB + PKCS7，输出 Base64。分别加密密码和固定明文 `{}` 作为 `captcha_payload`。

向同一 CAS URL POST `application/x-www-form-urlencoded`：

`text
username=<账号>
password=<AES密文>
captcha_payload=<AES密文>
croypto=<上面读到的值>
type=UsernamePassword
_eventId=submit
geolocation=
execution=<login-page-flowkey>
captcha_code=
```

成功返回 302，`Location` 为 `/portal/assets/auth-success.html?ticket=...`，并设新的会话 Cookie。接着 GET 这个 ticket URL：它返回静态成功页；程序中不依赖页面 JavaScript，直接查询下一工作流节点。CAS 页的 `croypto` 和 `flowkey` 必须每次重新读取，不能复用。

## 4. 选择电信并登录

再次调用 `getCurrentNode`，期望 `data.currentNodePath == "serviceSelection"`。然后：

```http
POST /eportal/network/serviceSelection
Content-Type: application/json

{"sessionId":"<sessionId>"}
```

响应 `data` 是数组。本次实测返回三项：`{"key":"电信","value":"ctcc"}`、`{"key":"移动","value":"cmcc"}`、`{"key":"联通","value":"unicom"}`。实现遍历 `IEnumerable`（不要假定 JSON 数组一定被反序列化为 `object[]`），选择 value 为 `ctcc` 或 key 含“电信”的项。

```http
POST /eportal/network/serviceLogin
Content-Type: application/json

{"sessionId":"<sessionId>","service":"ctcc"}
```

只有 `code == 200` 且 `data.authResult == "success"` 才算服务端接受登录；其后程序最多 5 次（间隔约 1 秒）请求连通性测试地址，必须 HTTP 200 且正文包含 `Microsoft Connect Test` 才写成功日志。带认证页劫持内容的 200 不算成功。

## 5. 在线检测、重连与状态

- 在线检查每 30 秒 GET `http://www.msftconnecttest.com/connecttest.txt`，检查正文而不是只看状态码，因此可识别返回 200 的强制认证页。
- 页面离线时先等 2 秒再测一次，以免瞬时抖动；确认离线且 `NetworkInterface.GetIsNetworkAvailable()` 为真才尝试登录。
- 登录流程使用新会话，不复用掉线前的 session/Cookie；失败按 10、20、40、80、160、300 秒退避（上限 300 秒），成功回到 30 秒检查。
- 源码中的 `/eportal/network/offline` 仅用于开发测试通过门户注销来验证重连，不在守护循环中调用。程序不调用第三方/远程保活服务，不依赖门户前端里只出现名字的 `keepAlive` 路径。
- 门户工作流完成后的旧 `sessionId` 可能被服务端作废，不能仅凭之后对它的 `userOnline` 结果判断当前是否在线。程序的“在线”定义是公网验证页正确返回。
- 日志中的 `telecom (ctcc)` 指所选运营商服务，不记录账号、密码或 token。

## 排查

若门户升级，优先对照浏览器开发者工具的 Network 面板，逐项看：index 302 参数、工作流节点名、CAS 表单字段、服务列表结构和 success 判定条件是否变化。若学校启用验证码或改单点登录，自动流程需重新评估，不应绕过新增的人机/二次验证。修改后请遵守学校使用规定，不要公开他人的认证材料或会话数据。
